"""The runner the harness gives unittest through its own ``main`` (``testRunner=``), because ``python -m unittest``
writes no report of each test that a file could hold: only its verbose lines on stderr. unittest itself runs every test
through its own ``TextTestRunner`` and prints what it always prints; the result class here only records what it is told
and, once the run is over, writes exactly one file, where ``DSSHARNESS_REPORT`` names, in the JUnit form the harness's
results reader reads: a ``<testcase>`` a test, named by its dotted id. The command's own arguments reach ``unittest.main``
unchanged (``module=None`` reads them as ``python -m unittest`` does). Measured with Python 3.14.3."""

import os
import sys
import unittest
from xml.sax.saxutils import escape, quoteattr

REPORT = os.environ.get("DSSHARNESS_REPORT")


class JunitResult(unittest.TextTestResult):
    """unittest's own text result, which also keeps what each test came to."""

    def __init__(self, *args, **kwargs):
        super().__init__(*args, **kwargs)
        self.cases = []

    def _record(self, test, status, message=None):
        # A test is recorded once: a failing subtest turns its test's line red, it does not add a test.
        for case in self.cases:
            if case[0] == test.id():
                if status != "passed":
                    case[1], case[2] = status, message
                return
        self.cases.append([test.id(), status, message])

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
            self._record(test, status, "subtest %s" % subtest.id() + ": " + self._exc_info_to_string(err, test))


class JunitRunner(unittest.TextTestRunner):
    """unittest's own runner, with the result class above; it writes the file once the run is over."""

    resultclass = JunitResult

    def run(self, test):
        result = super().run(test)
        write(result)
        return result


def write(result):
    if not REPORT:
        return
    failed = sum(1 for case in result.cases if case[1] == "failed")
    errors = sum(1 for case in result.cases if case[1] == "error")
    skipped = sum(1 for case in result.cases if case[1] == "skipped")
    lines = [
        '<?xml version="1.0" encoding="UTF-8"?>',
        '<testsuites name="unittest" tests="%d" failures="%d" errors="%d" skipped="%d">' % (len(result.cases), failed, errors, skipped),
        '<testsuite name="unittest" tests="%d" failures="%d" errors="%d" skipped="%d">' % (len(result.cases), failed, errors, skipped),
    ]
    for name, status, message in result.cases:
        lines.append('  <testcase name=%s time="0">' % quoteattr(name))
        if status == "failed":
            lines.append("    <failure message=%s>%s</failure>" % (quoteattr(message or ""), escape(message or "")))
        elif status == "error":
            lines.append("    <error message=%s>%s</error>" % (quoteattr(message or ""), escape(message or "")))
        elif status == "skipped":
            lines.append("    <skipped message=%s/>" % quoteattr(message or ""))
        lines.append("  </testcase>")
    lines.append("</testsuite>", "</testsuites>")
    with open(REPORT, "w", encoding="utf-8", newline="\n") as stream:
        stream.write("\n".join(lines) + "\n")


unittest.main(testRunner=JunitRunner, module=None, argv=["unittest", *sys.argv[1:]])
