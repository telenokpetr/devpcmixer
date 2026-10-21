import { readFileSync } from 'node:fs';
import assert from 'node:assert/strict';
import ts from '../../panel/node_modules/typescript/lib/typescript.js';

const source = readFileSync(new URL('../../panel/src/lib/volumeSync.ts', import.meta.url), 'utf8');
const compiled = ts.transpileModule(source, {compilerOptions:{target:ts.ScriptTarget.ES2022, module:ts.ModuleKind.ESNext}}).outputText;
const {VolumeSync} = await import('data:text/javascript;base64,' + Buffer.from(compiled).toString('base64'));
const realNow = Date.now;
let now = 0;
Date.now = () => now;
try {
  const sync = new VolumeSync();
  sync.begin('game');
  sync.set('game:creator', 'game', 81);
  assert.equal(sync.resolve('game:creator', 60), 81, 'old echo while dragging');
  assert.equal(sync.resolve('game:audience', 43), 43, 'mixes remain independent');
  now = 5000;
  assert.equal(sync.resolve('game:creator', 60), 81, 'long-held control stays protected');
  sync.end('game');
  assert.equal(sync.resolve('game:creator', 60), 81, 'release does not snap to old echo');
  assert.equal(sync.resolve('game:creator', 81), 81, 'agent confirms final value');
  assert.equal(sync.resolve('game:creator', 42), 42, 'external changes work after confirmation');
  sync.set('app:music', 'app:music', 90);
  assert.equal(sync.resolve('app:music', 55), 90, 'applications also preserve local volume');
  now += 2000;
  assert.equal(sync.resolve('app:music', 55), 55, 'rejected change expires');
  sync.set('device:id:with:colons', 'device:id:with:colons', 73);
  sync.clear();
  assert.equal(sync.resolve('device:id:with:colons', 31), 31, 'disconnect clears stale intents');
  console.log('PASS: volume echoes, release, acknowledgement, mix isolation, long drag, timeout and disconnect');
} finally { Date.now = realNow; }
