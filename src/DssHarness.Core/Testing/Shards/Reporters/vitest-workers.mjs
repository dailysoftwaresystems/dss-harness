// The reporter the harness gives vitest in a run of no file, because its listing says no project's workers. It writes exactly
// one file, where DSSHARNESS_REPORT names: the names of the projects limited to one worker, as a JSON array. Each is read
// as vitest has resolved it, from its command line, its environment and its configuration (vitest.projects, its reporters'
// own way to them). Tried with vitest 5.1.2.
import { writeFileSync } from 'node:fs';

export default class {
  onInit(vitest) {
    writeFileSync(process.env.DSSHARNESS_REPORT, JSON.stringify(vitest.projects.filter(project => project.config.maxWorkers === 1).map(project => project.name || '')));
  }
}
