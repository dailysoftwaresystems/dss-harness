'use strict';

// What the harness has Node.js load before a runner it asks how many workers it has: a machine of a thousand processors.
// jest, vitest and Playwright have as many as the machine's processors where nobody says how many, one on a machine of
// two, and answer only the number. Asked so, one is what the command, the environment or the configuration says. No test
// is run with it. Tried with jest 30.5.2, vitest 5.1.2 and Playwright 1.65.1.
const os = require('node:os');

const cpus = os.cpus();

os.availableParallelism = () => 1000;
os.cpus = () => Array.from({ length: 1000 }, (_, at) => cpus[at % Math.max(cpus.length, 1)] || { model: '', speed: 0, times: { user: 0, nice: 0, sys: 0, idle: 0, irq: 0 } });
require('node:module').syncBuiltinESMExports();
