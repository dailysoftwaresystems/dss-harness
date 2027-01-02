'use strict';

// What a test of the samples for Node.js holds while it runs, over every process of the run, as Held.cs has it for .NET's:
// files below SIDE_BY_SIDE, so a test that runs beside one its configuration keeps it from is red - in one run as in shards.
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');

const directory = process.env.SIDE_BY_SIDE || path.join(os.tmpdir(), 'side-by-side');
const at = name => path.join(directory, name);
const waits = milliseconds => new Promise(done => setTimeout(done, milliseconds));

/** Runs beside others, and beside none that runs alone. Its own file is there first: whichever of the two looks second sees the other's. */
async function beside(own) {
  fs.mkdirSync(directory, { recursive: true });
  fs.writeFileSync(at(`beside-${own}`), '', { flag: 'wx' });
  try {
    if (fs.existsSync(at('alone'))) throw new Error(`'${own}' ran beside a test that runs alone.`);
    await waits(600);
  } finally {
    fs.rmSync(at(`beside-${own}`));
  }
}

/** Runs beside nothing. */
async function alone(own) {
  fs.mkdirSync(directory, { recursive: true });
  fs.writeFileSync(at('alone'), own, { flag: 'wx' });
  try {
    const others = fs.readdirSync(directory).filter(name => name.startsWith('beside-'));
    if (others.length) throw new Error(`'${own}' runs alone, and ran beside ${others}.`);
    await waits(600);
  } finally {
    fs.rmSync(at('alone'));
  }
}

/** Runs beside the other, in one run: the runner is running files side by side, or nothing here shows anything. Asked only of a run that is not split. */
async function meets(own, other) {
  if (process.env.SIDE_BY_SIDE_MEET !== '1') return beside(own);
  fs.mkdirSync(directory, { recursive: true });
  fs.writeFileSync(at(`met-${own}`), '');
  for (let looked = 0; !fs.existsSync(at(`met-${other}`)); looked++) {
    if (looked === 600) throw new Error(`'${other}' never ran beside '${own}': no two files ran side by side.`);
    await waits(100);
  }
}

module.exports = { beside, alone, meets };
