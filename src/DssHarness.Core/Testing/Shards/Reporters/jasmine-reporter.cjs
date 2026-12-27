'use strict';

// The reporter the harness gives jasmine through its own hook (--reporter=<this file>), because jasmine writes no
// report of each test that a file could hold. It is the only reporter then (jasmine clears the others and adds this
// one), so it also prints one line a spec for the run's log. It writes exactly one file, where DSSHARNESS_REPORT names,
// in the JUnit form the harness's results reader reads: a <testcase> a spec the run ran or held pending, named by its
// full name, with the file it is in. Measured with jasmine 7.0.0 (jasmine-core 7.0.2): specDone comes for every spec,
// the ones the filter left out with status 'excluded' - those are no test of the run, and are named apart, each a
// <property name="excluded"> of the suite, so the harness holds every spec jasmine defined to its listing; specStarted
// comes for excluded specs too and is not counted; jasmineDone comes before jasmine exits, so the file is written there
// and not by a stream, which would lose its tail. What failed outside a spec - what a suite, or the run, set up or took
// down, or expected there - jasmine tells in suiteDone and jasmineDone alone, and it fails the run: each is named apart too,
// a <property name="outside">, so a run that failed by it is never taken for one its specs alone failed. A character XML cannot hold is written as U+FFFD, and a line's end or
// a tab by its number, which a reader keeps in an attribute.
const fs = require('node:fs');

const out = process.env.DSSHARNESS_REPORT;
const specs = [];
const excluded = [];
const outside = [];

function failedOutside(where, failures) {
  for (const failure of failures || []) {
    outside.push(`${where}: ${failure.message}`);
    process.stdout.write(`failed outside a spec, in ${where}: ${failure.message}\n`);
  }
}

function escaped(text) {
  return String(text)
    .replace(/[^\t\n\r\u0020-\uD7FF\uE000-\uFFFD\u{10000}-\u{10FFFF}]/gu, '\uFFFD')
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;')
    .replace(/\t/g, '&#9;')
    .replace(/\n/g, '&#10;')
    .replace(/\r/g, '&#13;');
}

module.exports = class HarnessReporter {
  specDone(result) {
    if (result.status === 'excluded') {
      excluded.push(result.fullName);
      return;
    }

    specs.push(result);
    process.stdout.write(`${result.status} ${result.fullName}\n`);
    for (const failure of result.failedExpectations) {
      process.stdout.write(`  ${failure.message}\n`);
    }
  }

  suiteDone(result) {
    failedOutside(result.fullName, result.failedExpectations);
  }

  jasmineDone(summary) {
    failedOutside('the whole run', summary.failedExpectations);

    if (!out) {
      return;
    }

    const failed = specs.filter((spec) => spec.status === 'failed').length;
    const skipped = specs.filter((spec) => spec.status !== 'passed' && spec.status !== 'failed').length;
    const counts = `tests="${specs.length}" failures="${failed}" skipped="${skipped}" time="${Number(summary.totalTime || 0) / 1000}"`;
    const lines = [
      '<?xml version="1.0" encoding="UTF-8"?>',
      `<testsuites name="jasmine" ${counts}>`,
      `<testsuite name="jasmine" ${counts}>`,
      '  <properties>',
      ...excluded.map((name) => `    <property name="excluded" value="${escaped(name)}"/>`),
      ...outside.map((failure) => `    <property name="outside" value="${escaped(failure)}"/>`),
      '  </properties>',
    ];

    for (const spec of specs) {
      lines.push(`  <testcase name="${escaped(spec.fullName)}" file="${escaped(spec.filename || '')}" time="${Number(spec.duration || 0) / 1000}">`);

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
