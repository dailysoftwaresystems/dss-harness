// The reporter the harness gives node:test through its own hook (--test-reporter=<this file as a file: URL>), because
// no reporter of Node's names a test's file: the junit reporter's classname is 'test' for every test, and TAP's top
// level is the describe suites. The events it is given carry the file of each test. It writes exactly one file, where
// --test-reporter-destination names, once at its end, in the shape jest's reporter writes - testResults a file, each
// with its assertionResults - which the harness's results reader reads with each test's file. Measured with Node.js
// 22.12.0: the events are objects {type, data}; a test's end is test:pass or test:fail, and one that did not run says so
// whichever it is - data.skip for one skipped by its option or by itself, data.todo for a todo - so those are read
// before the type; a suite's end has details.type 'suite', and a test that holds subtests, which Node counts as a test and
// which may fail of itself though each of them passed, has not, so it is told as the test it is - Node's junit reporter
// writes both as a testsuite, with no word of which it is or of how it came out. An event names a test by its own title alone and says how deep
// it nests, and test:start of each group and test comes before the end of any in it, so a test's fullName is the names of
// the groups it stands in and its title, parted as Node's own fullName parts them; a test run several times is told by
// which time it was, as Node's reporters tell it. A file that holds tests is told by test:complete alone,
// which is no test's end; one that holds none is reported by Node as one test named by the file, passed, which is a test
// of that file here as it is in Node's own reports. Each text is written as Unicode text: half of a surrogate pair, which
// a name may hold and JSON.stringify writes as an escape no Unicode text holds, as U+FFFD, as the jasmine reporter and
// the unittest program write what their reports cannot hold.
const files = new Map();

// Half of a surrogate pair alone: a high one no low one follows, or a low one no high one comes before.
const half = /[\uD800-\uDBFF](?![\uDC00-\uDFFF])|(?<![\uD800-\uDBFF])[\uDC00-\uDFFF]/g;

function clean(text) {
  return typeof text === 'string' ? text.replace(half, '\uFFFD') : text;
}

function fileOf(event) {
  const path = event.file || '';
  let file = files.get(path);

  if (!file) {
    file = { name: clean(path), assertionResults: [] };
    files.set(path, file);
  }

  return file;
}

function named(data) {
  const { name, repetition } = data;
  return repetition === undefined ? name : `${name} [${repetition.index + 1}/${repetition.count}]`;
}

export default async function* (source) {
  const started = [];

  for await (const event of source) {
    if (event && event.type === 'test:start' && event.data) {
      const nesting = event.data.nesting || 0;

      started.length = Math.min(started.length, nesting);
      started[nesting] = named(event.data);
    }

    if (!event || typeof event !== 'object' || (event.type !== 'test:pass' && event.type !== 'test:fail')) {
      continue;
    }

    const data = event.data || {};

    if (data.details && data.details.type === 'suite') {
      continue;
    }

    const status = data.todo ? 'todo' : data.skip ? 'pending' : event.type === 'test:pass' ? 'passed' : 'failed';
    const error = data.details && data.details.error;

    fileOf(data).assertionResults.push({
      title: clean(named(data)),
      fullName: clean([...started.slice(0, data.nesting || 0), named(data)].join(' > ')),
      status,
      duration: data.details && Number(data.details.duration_ms) || 0,
      failureMessages: status === 'failed' && error ? [clean(String(error.cause && error.cause.message || error.message || error))] : [],
    });
  }

  yield `${JSON.stringify({ testResults: [...files.values()] })}\n`;
}
