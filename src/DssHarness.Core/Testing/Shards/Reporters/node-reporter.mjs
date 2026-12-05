// The reporter the harness gives node:test through its own hook (--test-reporter=<this file as a file: URL>), because
// no reporter of Node's names a test's file: the junit reporter's classname is 'test' for every test, and TAP's top
// level is the describe suites. The events it is given carry the file of each test. It writes exactly one file, where
// --test-reporter-destination names, once at its end, in the shape jest's reporter writes - testResults a file, each
// with its assertionResults - which the harness's results reader reads with each test's file. Measured with Node.js
// 22.12.0: the events are objects {type, data}; a test's end is test:pass or test:fail, and one that did not run says so
// whichever it is - data.skip for one skipped by its option or by itself, data.todo for a todo - so those are read
// before the type; a suite's end has details.type 'suite'. A file that holds tests is told by test:complete alone,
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

export default async function* (source) {
  for await (const event of source) {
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
      title: clean(data.name),
      fullName: clean(data.name),
      status,
      duration: data.details && Number(data.details.duration_ms) || 0,
      failureMessages: status === 'failed' && error ? [clean(String(error.cause && error.cause.message || error.message || error))] : [],
    });
  }

  yield `${JSON.stringify({ testResults: [...files.values()] })}\n`;
}
