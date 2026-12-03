"""The program the harness gives Python in the place of ``python -m unittest``, which writes no report of each test that a
file could hold: only its verbose lines on stderr. unittest's own ``main`` reads the command's arguments unchanged
(``module=None`` reads them as ``python -m unittest`` does), so a ``-k`` pattern, a discovery and a top level are read as
the command gives them.

Asked to list (``DSSHARNESS_LIST`` is ``1``), its runner walks the suite unittest's loader made, writes each test's dotted
id, a line each, to the file ``DSSHARNESS_REPORT`` names, and runs nothing: what a test module prints as it is imported
reaches the console, never the listing. Asked to run, unittest's own ``TextTestRunner`` runs every test and prints what it
always prints; the result class here records what each test came to and how long it took, and once the run is over writes
exactly one file there, in the JUnit form the harness's results reader reads: a ``<testcase>`` a test, named by its dotted
id. What a class's or a module's fixture came to - a ``setUpClass`` that skips, a ``setUpModule`` that fails - is told of
each test of that class or module the run was given, as unittest tells it of the fixture alone; a subtest's outcome is its
test's, and a test one of whose subtests skips ran: unittest tells no success of it then, so it is passed unless another
part of it fails or it skips itself. A character XML cannot hold is written as U+FFFD.

Where ``DSSHARNESS_TOP_LEVEL`` names a directory, it is put first on ``sys.path``, as unittest's discovery puts its top
level: what a discovery listed by ids from there is importable by those ids in a run that names them. Read against
CPython 3.14's ``unittest`` (``main.py``, ``suite.py``, ``case.py``); the listing measured with Python 3.14.3."""

import os
import sys
import time
import unittest
from xml.sax.saxutils import escape, quoteattr

REPORT = os.environ.get("DSSHARNESS_REPORT")
LISTING = os.environ.get("DSSHARNESS_LIST") == "1"
TOP_LEVEL = os.environ.get("DSSHARNESS_TOP_LEVEL")

if TOP_LEVEL:
    sys.path.insert(0, TOP_LEVEL)


def tests_of(suite):
    """Every test a suite holds, at any depth, in its order, walked with a stack of its own rather than recursion."""
    stack = [iter(suite)]
    while stack:
        for item in stack[-1]:
            if isinstance(item, unittest.TestSuite):
                stack.append(iter(item))
                break
            yield item
        else:
            stack.pop()


def clean(text):
    """``text`` as XML 1.0 holds it: each character it refuses - a control character, a lone surrogate - as U+FFFD."""
    return "".join(
        character
        if character in "\t\n\r"
        or "\x20" <= character <= "\ud7ff"
        or "\ue000" <= character <= "\ufffd"
        or "\U00010000" <= character <= "\U0010ffff"
        else "\ufffd"
        for character in str(text)
    )


def put(text):
    """Writes ``text``, whole, to the one file ``DSSHARNESS_REPORT`` names: a listing or a report, whichever was asked."""
    with open(REPORT, "w", encoding="utf-8", newline="\n") as stream:
        stream.write(text)


class Lister(unittest.TextTestRunner):
    """A runner that writes the id of each test it is given and runs none of them."""

    def run(self, test):
        put("".join(item.id() + "\n" for item in tests_of(test)))
        return unittest.TestResult()


class JunitResult(unittest.TextTestResult):
    """unittest's own text result, which also keeps what each test came to, by its id, in the order first told."""

    def __init__(self, *args, **kwargs):
        super().__init__(*args, **kwargs)
        self.cases = {}
        self.started = {}
        self.classes = {}
        self.modules = {}

    def held(self, test):
        """The tests a result is of: a fixture's stands for each test of its class or module, any other for itself."""
        if isinstance(test, unittest.suite._ErrorHolder):
            name, _, owner = test.description.partition(" (")
            owner = owner[:-1] if owner.endswith(")") else owner
            tests = self.classes.get(owner) or self.modules.get(owner)
            if tests:
                return tests
        return [test.id()]

    def _record(self, test, status, message=None):
        # A test is recorded once: what did not pass - a failing subtest, a fixture after it - turns its line red.
        for name in self.held(test):
            case = self.cases.get(name)
            if case is None:
                self.cases[name] = [status, message, 0.0]
            elif status != "passed":
                case[0], case[1] = status, message

    def startTest(self, test):
        super().startTest(test)
        self.started[test.id()] = time.perf_counter()

    def stopTest(self, test):
        super().stopTest(test)
        began = self.started.pop(test.id(), None)
        case = self.cases.get(test.id())
        if began is not None and case is not None:
            case[2] = time.perf_counter() - began

    def addSuccess(self, test):
        super().addSuccess(test)
        self._record(test, "passed")

    def addError(self, test, err):
        super().addError(test, err)
        self._record(test, "error", self._exc_info_to_string(err, test))

    def addFailure(self, test, err):
        super().addFailure(test, err)
        self._record(test, "failed", self._exc_info_to_string(err, test))

    def addSkip(self, test, reason):
        super().addSkip(test, reason)
        # A subtest that skips: its test ran, though unittest tells no success of a test once a subtest of it skipped
        # (testPartExecutor); what else of it fails, or its own skip, is recorded over this.
        if isinstance(test, unittest.case._SubTest):
            self._record(test.test_case, "passed")
        else:
            self._record(test, "skipped", reason)

    def addExpectedFailure(self, test, err):
        super().addExpectedFailure(test, err)
        self._record(test, "passed")

    def addUnexpectedSuccess(self, test):
        super().addUnexpectedSuccess(test)
        self._record(test, "failed", "unexpectedly passed")

    def addSubTest(self, test, subtest, err):
        super().addSubTest(test, subtest, err)
        if err is not None:
            status = "error" if not issubclass(err[0], test.failureException) else "failed"
            self._record(test, status, "subtest %s: %s" % (subtest.id(), self._exc_info_to_string(err, test)))


class JunitRunner(unittest.TextTestRunner):
    """unittest's own runner, with the result class above, told which tests each class and module holds; it writes the file once the run is over."""

    resultclass = JunitResult

    def run(self, test):
        self.classes = {}
        self.modules = {}
        for item in tests_of(test):
            kind = type(item)
            self.classes.setdefault("%s.%s" % (kind.__module__, kind.__qualname__), []).append(item.id())
            self.modules.setdefault(kind.__module__, []).append(item.id())
        result = super().run(test)
        write(result)
        return result

    def _makeResult(self):
        result = super()._makeResult()
        result.classes = self.classes
        result.modules = self.modules
        return result


def write(result):
    if not REPORT:
        return
    cases = result.cases
    failed = sum(1 for case in cases.values() if case[0] == "failed")
    errors = sum(1 for case in cases.values() if case[0] == "error")
    skipped = sum(1 for case in cases.values() if case[0] == "skipped")
    counts = 'tests="%d" failures="%d" errors="%d" skipped="%d"' % (len(cases), failed, errors, skipped)
    lines = [
        '<?xml version="1.0" encoding="UTF-8"?>',
        '<testsuites name="unittest" %s>' % counts,
        '<testsuite name="unittest" %s>' % counts,
    ]
    for name, (status, message, seconds) in cases.items():
        said = clean(message or "")
        lines.append('  <testcase name=%s time="%.6f">' % (quoteattr(clean(name)), seconds))
        if status == "failed":
            lines.append("    <failure message=%s>%s</failure>" % (quoteattr(said), escape(said)))
        elif status == "error":
            lines.append("    <error message=%s>%s</error>" % (quoteattr(said), escape(said)))
        elif status == "skipped":
            lines.append("    <skipped message=%s/>" % quoteattr(said))
        lines.append("  </testcase>")
    lines.extend(["</testsuite>", "</testsuites>"])
    put("\n".join(lines) + "\n")


unittest.main(testRunner=Lister if LISTING else JunitRunner, module=None, argv=["unittest", *sys.argv[1:]], exit=not LISTING)
