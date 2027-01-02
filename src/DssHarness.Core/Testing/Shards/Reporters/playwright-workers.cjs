'use strict';

// The reporter the harness gives Playwright beside its JSON one as it lists tests, because no report of Playwright's
// says a project's own limit of workers (testProject.workers). It writes exactly one file, where DSSHARNESS_REPORT
// names: the names of the projects the configuration limits to one worker, as a JSON array. The limit is read of the
// configuration as its file gives it, which Playwright has loaded already, TypeScript or not, and hands from what it
// loaded; config.configFile is Playwright's own word for the file. Tried with Playwright 1.65.1, a configuration in
// JavaScript and one in TypeScript.
const fs = require('node:fs');
const { pathToFileURL } = require('node:url');

async function configured(file) {
  let given;
  try {
    given = require(file);
  } catch {
    given = await import(pathToFileURL(file).href);
  }
  while (given && given.default) given = given.default;
  return given || {};
}

module.exports = class {
  onBegin(config) {
    this.config = config;
  }

  async onEnd() {
    const file = this.config && this.config.configFile;
    const projects = (file && (await configured(file)).projects) || [];
    const limited = projects.filter(project => project.workers === 1).map(project => project.name || '');
    fs.writeFileSync(process.env.DSSHARNESS_REPORT, JSON.stringify(limited));
  }

  printsToStdio() {
    return false;
  }
};
