import { readFileSync } from 'node:fs';
import vm from 'node:vm';
import assert from 'node:assert/strict';

const html = readFileSync(new URL('../../panel/public/lite.html', import.meta.url), 'utf8');
const source = html.match(/<script>([\s\S]*?)<\/script>/)[1].replace(/\r\n/g, '\n');
const elements = new Map();
function element() {
  return { className: '', style: {}, textContent: '', children: [], handlers: {}, attrs:{},
    setAttribute(key,value) { this.attrs[key] = value; },
    removeAttribute(key) { delete this.attrs[key]; },
    getAttribute(key) { return this.attrs[key] ?? null; },
    addEventListener(name, fn) { this.handlers[name] = fn; },
    appendChild(child) { this.children.push(child); },
    querySelector(name) { return this[name] ||= element(); },
    getElementsByTagName() { return [this.button ||= element()]; },
    getBoundingClientRect() { return { top: 0, height: 100 }; } };
}
let serial = 0, now = 100250;
class ClockDate extends Date {
  constructor(...args) { super(...(args.length ? args : [now])); }
  static now() { return now; }
}
const timers = new Map(), timeouts = new Map(), sent = [], clockSamples = [];
const frames = new Map();
const documentHandlers = new Map();
const windowHandlers = new Map();
const context = vm.createContext({ console, location: { host: 'pc:4780', search: '' },
  Date: ClockDate, clockSamples,
  document: { body: element(), getElementById(id) { if (!elements.has(id)) elements.set(id, element()); return elements.get(id); }, createElement: element, createElementNS: element, addEventListener(name, fn) { documentHandlers.set(name, fn); } },
  window: { navigator: {standalone:true}, addEventListener(name,fn) { windowHandlers.set(name,fn); },
    webkitRequestAnimationFrame(fn) { frames.set(++serial,fn); return serial; },
    webkitCancelAnimationFrame(id) { frames.delete(id); } }, localStorage: { getItem() { return null; }, setItem() {} },
  setInterval(fn) { timers.set(++serial, fn); return serial; }, clearInterval(id) { timers.delete(id); },
  setTimeout(fn, delay) { timeouts.set(++serial, {fn, delay}); return serial; }, clearTimeout(id) { timeouts.delete(id); },
  WebSocket: function () { this.readyState = 1; this.send = text => sent.push(JSON.parse(text)); }
});
context.window.localStorage=context.localStorage; context.window.document=context.document;
vm.runInContext(readFileSync(new URL('../../panel/public/saver-settings.js', import.meta.url), 'utf8'),context);
vm.runInContext(source.replace('  applyTheme();\n', `
  applyTheme();
  connect();
  window.test = { online: online, buildStrip: buildStrip, setVolume: setVolume, merge: mergeVolumes,
    bindVoice: bindVoice, setVoice: function (value) { voice = value; },
    state: function (mix) { mixer = { activeMix: mix, channels: [{id: 'game', creator: 10, audience: 40}] }; },
    saver: function () { saverOn = true; }, socket: function () { return ws; },
    receive: handle,
    startClock: function () { saverOn = true; drawClock = function () { clockSamples.push(Date.now()); }; refreshSaverClock(); }, stopClock: stopSaver };
`), context);
const api = context.window.test;
api.state('creator'); api.setVolume('game', 10); api.setVolume('game', 20);
api.state('audience'); api.setVolume('game', 30); api.setVolume('game', 40);
for (const fn of [...timers.values()]) fn();
assert.deepEqual(sent.filter(x => x.type === 'set_volume').map(x => [x.mix, x.value]),
  [['creator', 10], ['audience', 30], ['creator', 20], ['audience', 40]]);
api.saver(); api.online();
assert.equal(sent.at(-1).type, 'subscribe');
assert.equal(sent.at(-1).streams[0], 'metrics');
const strip = api.buildStrip('game'), track = strip.querySelector('.track');
strip.querySelector('.val').textContent = 40;
function touch(identifier, clientY) { return { identifier, clientY }; }
const first = touch(1, 10), second = touch(2, 80);
track.handlers.touchstart({ preventDefault() {}, touches: [first, second], changedTouches: [second] });
assert.equal(strip.querySelector('.val').textContent, 40, 'touching a knob must not jump the volume');
track.handlers.touchmove({ preventDefault() {}, changedTouches: [touch(1, 99)] });
assert.equal(strip.querySelector('.val').textContent, 40);
track.handlers.touchmove({ preventDefault() {}, changedTouches: [touch(2, 60)] });
assert.equal(strip.querySelector('.val').textContent, 53);
function echo(value) {
  const msg = {channels:[{id:'game', creator:10, audience:value}]};
  api.merge(msg);
  return msg.channels[0].audience;
}
assert.equal(echo(40), 53, 'old volume echo cannot fight a touch');
track.handlers.touchend({changedTouches:[touch(2,60)]});
assert.equal(sent.at(-1).value, 53, 'touch release flushes final volume immediately');
assert.equal(echo(40), 53, 'old volume echo after release stays protected');
assert.equal(echo(53), 53, 'final value is acknowledged');
assert.equal(echo(42), 42, 'external changes resume after acknowledgement');
const frozenSocket = api.socket();
now += 26000;
[...timers.values()].find(fn => fn.name === 'checkConnection')();
assert.notEqual(api.socket(), frozenSocket, 'an open but silent socket is replaced');
const resumedSocket = api.socket();
frozenSocket.onclose();
assert.equal(api.socket(), resumedSocket, 'late close from the old socket cannot break the new session');
resumedSocket.onopen();
resumedSocket.onmessage({data:JSON.stringify({type:'welcome',paired:true,agent:{name:'PC'}})});
assert.ok(sent.slice(-2).every(m => m.type === 'subscribe'), 'reconnect restores stream subscriptions');
api.socket().onclose();
assert.equal(timers.size, 0, 'ping and volume timers are cleared on disconnect');
api.startClock();
const clockTimeouts = () => [...timeouts.values()].filter(t => t.fn.name === 'refreshSaverClock');
assert.equal(clockTimeouts()[0].delay, 770, 'clock aligns with the wall-clock second');
now += 3750;
clockTimeouts()[0].fn();
assert.equal(clockSamples.at(-1), now, 'delayed callback displays current time immediately');
assert.equal(clockTimeouts().length, 1, 'only one clock timer remains');
now += 2380;
documentHandlers.get('visibilitychange')();
assert.equal(clockSamples.at(-1), now, 'clock refreshes immediately on resume');
assert.equal(clockTimeouts().length, 1, 'resume does not duplicate the timer');
// A standalone home-screen restore can silently lose a callback without a visibility event.
function frame() {
  const [id, fn] = [...frames.entries()][0]; frames.delete(id); fn();
}
function loseClockTimeout() {
  for (const [id,t] of timeouts) if (t.fn.name === 'refreshSaverClock') timeouts.delete(id);
}
loseClockTimeout();
now += 3600000;
frame();
assert.equal(clockSamples.at(-1), now, 'frame resumes current seconds after a lost timeout and no lifecycle event');
assert.equal(clockTimeouts().length, 1, 'frame recreates the lost timer');
const draws = clockSamples.length;
for (let i=0; i<60; i++) frame();
assert.equal(clockSamples.length, draws, 'frame recovery does not repaint the clock 60 times per second');
assert.equal(frames.size, 1, 'frame recovery has a single pending request');
frames.clear(); // Conversely, the OS can discard the rendering callback.
now += 1200;
clockTimeouts()[0].fn();
assert.equal(clockSamples.at(-1), now, 'timer works independently of frames');
assert.equal(frames.size, 1, 'timer recreates a lost rendering callback');
loseClockTimeout(); frames.clear();
now += 1200;
api.receive({type:'ping'});
assert.equal(clockSamples.at(-1), now, 'incoming events recover both callbacks without waiting for focus');
assert.equal(frames.size, 1);
assert.equal(clockTimeouts().length, 1);
now += 1200;
windowHandlers.get('pageshow')();
assert.equal(clockSamples.at(-1), now, 'home-screen pageshow refreshes time immediately');
api.stopClock();
assert.equal(clockTimeouts().length, 0, 'closing screensaver cancels clock updates');
assert.equal(frames.size, 0, 'closing screensaver cancels the rendering recovery loop');
let voiceToggles = 0;
api.setVoice({toggle() { voiceToggles++; }});
const voiceButton = element(); api.bindVoice(voiceButton, 'toggle');
const finger = {identifier:7,clientX:20,clientY:30};
const voiceEvent = changedTouches => ({touches:[finger],changedTouches,preventDefault(){},stopPropagation(){}});
voiceButton.handlers.touchstart(voiceEvent([finger]));
assert.equal(voiceToggles,0,'touchstart does not attempt an iOS 9 unlock');
voiceButton.handlers.touchend(voiceEvent([{...finger,identifier:8}]));
assert.equal(voiceToggles,0,'another finger cannot activate voice');
voiceButton.handlers.touchend(voiceEvent([finger]));
assert.equal(voiceToggles,1,'voice starts synchronously in its own touchend');
voiceButton.handlers.click(voiceEvent([]));
assert.equal(voiceToggles,1,'the delayed synthetic click cannot switch voice off again');
now += 900;
voiceButton.handlers.click(voiceEvent([]));
assert.equal(voiceToggles,2,'desktop/keyboard click still works');
voiceButton.handlers.touchstart(voiceEvent([finger]));
voiceButton.handlers.touchmove(voiceEvent([{...finger,clientY:70}]));
voiceButton.handlers.touchend(voiceEvent([finger]));
assert.equal(voiceToggles,2,'scrolling across the button does not activate audio');
console.log('PASS: iOS touchend voice activation and click deduplication; volume gestures; silent socket recovery; clock lifecycle and cleanup');
