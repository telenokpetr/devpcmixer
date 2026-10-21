import { readFileSync } from 'node:fs';
import vm from 'node:vm';
import assert from 'node:assert/strict';

const frames = new Map(), angles = [];
let serial = 0, facePaints = 0;
const context = new Proxy({}, { get(target, key) {
  if (key === 'rotate') return angle => angles.push(angle * 180 / Math.PI);
  if (key === 'fillText') return text => { if (text === 'VU') facePaints++; };
  if (key === 'createRadialGradient') return () => ({ addColorStop() {} });
  return target[key] ?? (() => {});
} });
const canvas = { width: 800, height: 800, getContext: () => context, getBoundingClientRect: () => ({ width: 400, height: 400 }) };
const window = { devicePixelRatio: 2, document: { addEventListener() {}, createElement: () => ({ width: 0, height: 0, getContext: () => context }) }, addEventListener() {}, removeEventListener() {},
  requestAnimationFrame(fn) { frames.set(++serial, fn); return serial; },
  cancelAnimationFrame(id) { frames.delete(id); }
};
vm.runInNewContext(readFileSync(new URL('../../panel/public/vintage-meter.js', import.meta.url), 'utf8'), {
  window, Image: function () {}, setTimeout, clearTimeout,
});
const meter = window.DeckPanelMeter.create(canvas);
assert.equal(window.DeckPanelMeter.fps, 30);
assert.equal(canvas.width, 800);
angles.length = 0;
meter.setLevel(1);
function tick(time) { for (const [id, frame] of [...frames]) { frames.delete(id); frame(time); } }
for (let i = 0; i <= 60; i++) tick(i * 1000 / 60);
assert.equal(angles.length, 14, 'small changes retain at least 14 intermediate frames');
assert.equal(frames.size, 0, 'settled meter stops requesting frames');
meter.setLevel(1);
assert.equal(frames.size, 0, 'identical VU messages do not restart animation');
angles.length = 0;
for (let i = 0; i <= 60; i++) {
  meter.setLevel(i % 12 < 6 ? 100 : 50);
  tick(2000 + i * 1000 / 60);
}
assert.ok(angles.length >= 29 && angles.length <= 31, `30 fps cap: got ${angles.length} frames`);
assert.ok(angles.every(a => a >= -65 && a <= 65), 'needle stays inside the scale');
assert.ok(Math.abs(angles[0] - angles[1]) < 60, 'needle interpolates rather than jumping');
assert.equal(facePaints, 1, 'static artwork, scales and text are drawn once, not each frame');
meter.destroy();
assert.equal(frames.size, 0, 'destroy cancels pending animation');
const legacyTimers = new Map();
let legacyNow = 100000;
class LegacyDate extends Date { static now() { return legacyNow; } }
const legacyWindow = { ...window, navigator:{standalone:true,userAgent:'iPad; CPU OS 9_3_5 like Mac OS X'},
  requestAnimationFrame() { throw new Error('old standalone must not depend on RAF'); } };
vm.runInNewContext(readFileSync(new URL('../../panel/public/vintage-meter.js', import.meta.url), 'utf8'), {
  window:legacyWindow, Image:function(){}, Date:LegacyDate,
  setTimeout(fn,delay) { legacyTimers.set(++serial,{fn,delay}); return serial; },
  clearTimeout(id) { legacyTimers.delete(id); },
});
const legacyMeter = legacyWindow.DeckPanelMeter.create(canvas);
angles.length = 0;
for (let i=0; i<30; i++) {
  legacyMeter.setLevel(i % 12 < 6 ? 100 : 50);
  const entry = [...legacyTimers.entries()][0];
  assert.ok(entry, 'legacy standalone schedules timer animation');
  assert.ok(Math.abs(entry[1].delay - 1000/30) < .01, 'legacy timer still runs at 30 fps');
  legacyNow += 1000/30; legacyTimers.delete(entry[0]); entry[1].fn();
}
assert.equal(angles.length, 30, 'legacy timer renders each intermediate frame');
legacyTimers.clear(); legacyNow += 2000;
legacyMeter.setLevel(100);
assert.equal(legacyTimers.size, 1, 'fresh levels restart a silently discarded animation callback');
legacyMeter.destroy();
assert.equal(legacyTimers.size, 0, 'legacy animation is cleaned up');
console.log('PASS: 30 fps RAF and iOS 9 standalone timer rendering, smooth needle, recovery and cleanup');
