'use strict';

// The reporter the harness gives jasmine through its own hook (--reporter=<this file>), because jasmine writes no
// report of each test that a file could hold. It is the only reporter then (jasmine clears the others and adds this
// one), so it also prints one line a spec for the run's log. It writes exactly one file, where DSSHARNESS_REPORT names,
// in the JUnit form the harness's results reader reads: a <testcase> a spec, named by its full name. Measured with
// jasmine 7.0.0 (jasmine-core 7.0.2): specDone comes for every spec, filtered ones with status 'excluded'; specStarted
// comes for excluded specs too and is not counted; jasmineDone comes before jasmine exits, so the file is written there
// and not by a stream, which would lose its tail.
const fs = require('node:fs');

const out = process.env.DSSHARNESS_REPORT;
const specs = [];

function escaped(text) {
  return String(text).replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;');
}

module.exports = class HarnessReporter {
  specDone(result) {
    specs.push(result);
    process.stdout.write(`${result.status} ${result.fullName}\n`);
    for (const failure of result.failedExpectations) {
      process.stdout.write(`  ${failure.message}\n`);
    }
  }

  jasmineDone(summary) {
    if (!out) {
      return;
    }

    const failed = specs.filter((spec) => spec.status === 'failed').length;
    const skipped = specs.filter((spec) => spec.status !== 'passed' && spec.status !== 'failed').length;
    const lines = [
      '<?xml version="1.0" encoding="UTF-8"?>',
      `<testsuites name="jasmine" tests="${specs.length}" failures="${failed}" skipped="${skipped}" time="${Number(summary.totalTime || 0) / 1000}">`,
      `<testsuite name="jasmine" tests="${specs.length}" failures="${failed}" skipped="${skipped}" time="${Number(summary.totalTime || 0) / 1000}">`,
    ];

    for (const spec of specs) {
      lines.push(`  <testcase name="${escaped(spec.fullName)}" time="${Number(spec.duration || 0) / 1000}">`);

      if (spec.status === 'failed') {
        for (const failure of spec.failedExpectations) {
          lines.push(`    <failure message="${escaped(failure.message)}">${escaped(failure.stack || '')}</failure>`);
        }
      } else if (spec.status !== 'passed') {
        lines.push(`    <skipped message="${escaped(spec.pendingReason || spec.status)}"/>`);
      }

      lines.push('  </testcase>');
    }

    lines.push('</testsuite>', '</testsuites>');
    fs.writeFileSync(out, lines.join('\n') + '\n');
  }
};
