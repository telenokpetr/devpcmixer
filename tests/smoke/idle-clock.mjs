import { readFileSync } from 'node:fs';
import vm from 'node:vm';
import assert from 'node:assert/strict';

let now = 0, serial = 0, opened = 0, closed = 0;
const timers = new Map(), documentEvents = new Map(), windowEvents = new Map();
const document = { hidden: false, addEventListener: (name, fn) => documentEvents.set(name, fn), removeEventListener: name => documentEvents.delete(name) };
const window = { document, PointerEvent: function () {}, addEventListener: (name, fn) => windowEvents.set(name, fn), removeEventListener: name => windowEvents.delete(name) };
vm.runInNewContext(readFileSync(new URL('../../panel/public/idle-clock.js', import.meta.url), 'utf8'), {
  window, Date: { now: () => now }, setTimeout(fn, delay) { timers.set(++serial, {fn, at: now + delay}); return serial; }, clearTimeout: id => timers.delete(id),
});
const idle = window.DeckPanelIdle.create({timeout: 60000, ignore: event => event.voice, show: () => opened++, hide: () => closed++});
function advance(to) {
  now = to;
  for (const [id, timer] of [...timers]) if (timer.at <= now) { timers.delete(id); timer.fn(); }
}
function input(type, extra = {}) {
  const event = { type, cancelable: true, preventDefault() { this.prevented = true; }, stopImmediatePropagation() { this.stopped = true; }, ...extra };
  documentEvents.get(type)(event); return event;
}
advance(59999); assert.equal(opened, 0);
advance(60000); assert.equal(opened, 1, 'opens after exactly one idle minute');
const wake = input('keydown', {code: 'Escape'});
assert.ok(wake.prevented && wake.stopped, 'wake input does not reach panel controls');
assert.equal(closed, 1); input('keyup', {code: 'Escape'});
advance(119000); input('pointermove'); advance(120000);
assert.equal(opened, 1, 'mouse movement resets the deadline');
advance(179000); assert.equal(opened, 2);
idle.wake(); input('pointerdown', {pointerId: 7});
advance(250000); assert.equal(opened, 2, 'held fader prevents screensaver');
input('pointerup', {pointerId: 7}); advance(309999); assert.equal(opened, 2);
advance(310000); assert.equal(opened, 3, 'minute starts after release');
idle.wake(); document.hidden = true; advance(375000); assert.equal(opened, 3);
document.hidden = false; documentEvents.get('visibilitychange')();
assert.equal(opened, 4, 'returning after an idle minute opens the clock');
idle.wake(); input('pointermove', {isTrusted: false}); advance(435000);
assert.equal(opened, 5, 'synthetic events cannot keep the panel awake');
const beforeVoice = closed;
input('keydown', {voice: true, code: 'Enter'});
assert.equal(closed, beforeVoice, 'clock voice controls work without dismissing an active screensaver');
idle.destroy(); assert.equal(timers.size, 0); assert.equal(documentEvents.size, 0); assert.equal(windowEvents.size, 0);
console.log('PASS: 60-second idle clock, mouse/keyboard wake, held controls, visibility and cleanup');
