// The reporter the harness gives node:test through its own hook (--test-reporter=<this file as a file: URL>), because
// no reporter of Node's names a test's file: the junit reporter's classname is 'test' for every test, and TAP's top
// level is the describe suites. The events it is given carry the file of each test. It writes exactly one file, where
// --test-reporter-destination names, once at its end, in the shape jest's reporter writes - testResults a file, each
// with its assertionResults - which the harness's results reader reads with each test's file. Measured with Node.js
// 22.12.0: the events are objects {type, data}; a test's end is test:pass, or test:fail with data.skip or data.todo
// for one that did not run; a suite's end has details.type 'suite'; the file itself is a test of nesting 0 whose name
// is its file, which is not a test.
const files = new Map();

function fileOf(event) {
  const path = event.file || '';
  let file = files.get(path);

  if (!file) {
    file = { name: path, assertionResults: [], startTime: null, endTime: null };
    files.set(path, file);
  }

  return file;
}

export default async function* (source) {
  for await (const event of source) {
    if (!event || typeof event !== 'object' || typeof event.type !== 'string') {
      continue;
    }

    const data = event.data || {};

    if (event.type !== 'test:pass' && event.type !== 'test:fail') {
      continue;
    }

    if (data.details && data.details.type === 'suite') {
      continue;
    }

    // The file's own test: it says the file ran, not a test in it.
    if (data.nesting === 0 && data.name === data.file) {
      const file = fileOf(data);
      file.startTime = file.startTime === null ? 0 : file.startTime;
      file.endTime = 0;
      continue;
    }

    const status = event.type === 'test:pass' ? 'passed' : data.todo ? 'todo' : data.skip ? 'pending' : 'failed';
    const error = data.details && data.details.error;

    fileOf(data).assertionResults.push({
      title: data.name,
      fullName: data.name,
      status,
      duration: data.details && Number(data.details.duration_ms) || 0,
      failureMessages: status === 'failed' && error ? [String(error.cause && error.cause.message || error.message || error)] : [],
    });
  }

  yield `${JSON.stringify({ testResults: [...files.values()] })}\n`;
}
