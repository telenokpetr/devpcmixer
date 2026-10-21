import fs from 'node:fs';
import vm from 'node:vm';
import assert from 'node:assert/strict';
const script = fs.readFileSync(new URL('../../panel/public/radio.js', import.meta.url), 'utf8');
function fixture(saved, legacy = false, protocol = 'http:') {
  let date = new Date(2026, 9, 20, 7, 59, 59), serial = 0, interval;
  const timers = new Map(), events = new Map(), handlers = new Map(), storage = new Map();
  if (saved) storage.set('dp.radio.sputnik.schedule', JSON.stringify(saved));
  const audio = { paused: true, src: '', selected: '', plays: [], error: null, ended: false,
    setAttribute() {}, removeAttribute() { this.src = ''; }, load() { this.selected = this.src; }, pause() { this.paused = true; },
    play() { assert.equal(this.selected,this.src,'new source must be selected before play, including after an empty resource'); this.paused = false; this.plays.push(this.src); return undefined; }, // Safari 9 has no play Promise.
    addEventListener(n, fn) { handlers.set(n, fn); }, removeEventListener(n) { handlers.delete(n); } };
  const window = { document: { addEventListener(n, f) { events.set(n, f); }, removeEventListener(n) { events.delete(n); } },
    navigator: {userAgent: legacy ? 'Mozilla/5.0 (iPad; CPU OS 9_3_5 like Mac OS X)' : ''}, location: {protocol},
    addEventListener(n, f) { events.set(n, f); }, removeEventListener(n) { events.delete(n); },
    setInterval(fn) { interval = fn; return ++serial; }, clearInterval() { interval = null; },
    setTimeout(fn, delay) { timers.set(++serial, {fn, delay}); return serial; }, clearTimeout(id) { timers.delete(id); },
    localStorage: { getItem(k) { return storage.get(k); }, setItem(k, v) { storage.set(k, v); } } };
  vm.runInNewContext(script, {window, Date, JSON, Number});
  const engine = window.DeckPanelRadio.create({audio, now: () => date});
  return { engine, audio, timers, handlers, events, storage,
    api: window.DeckPanelRadio,
    at(h, m = 0, day = 20) { date = new Date(2026, 9, day, h, m); interval(); },
    emit(name) { handlers.get(name)(); },
  };
}
const schedule = { enabled: true, start: '08:00', stopEnabled: true, stop: '22:00' };
const f = fixture();
assert.equal(f.audio.plays.length, 0, 'no automatic stream request before a gesture');
assert.equal(f.engine.configure({...schedule,start:'25:00'}),false);
assert.equal(f.engine.configure({...schedule,stop:'08:00'}),false);
assert.equal(f.engine.configure(schedule),true);
assert.equal(f.audio.plays[0],'/radio-silence.wav','schedule activation primes the same media element synchronously and silently');
f.emit('playing');
assert.equal(f.engine.state().ready,true);
f.at(8);
assert.equal(f.audio.plays.at(-1),'/api/radio/sputnik');
f.emit('playing');
assert.equal(f.engine.state().playing,true);
f.engine.setSpeaking(true);
assert.equal(f.audio.paused,true,'pause radio while the clock speaks');
f.engine.setSpeaking(false); f.emit('playing');
assert.equal(f.engine.state().playing,true,'resume a fresh live stream after speech');
const count=f.audio.plays.length;
f.at(8,1); f.events.get('pageshow')();
assert.equal(f.audio.plays.length,count,'no playback restart on identical state');
f.engine.toggle(); f.at(8,2);
assert.equal(f.engine.state().wanted,false,'manual pause survives scheduling ticks');
f.at(8,0,21); f.emit('playing');
assert.equal(f.engine.state().playing,true,'next day starts at the next alarm');
f.at(22,0,21);
assert.equal(f.engine.state().wanted,false,'scheduled stop closes the stream');
assert.equal(f.audio.src,'');
const reload=fixture(schedule);
reload.at(8);
assert.equal(reload.audio.plays.length,0,'saved schedule never bypasses a fresh Safari gesture requirement');
assert.match(reload.engine.state().error,/Нажми/);
reload.engine.toggle(); reload.emit('playing');
assert.equal(reload.engine.state().playing,true);
reload.audio.error={code:2}; reload.emit('error');
assert.equal(reload.timers.size,1,'network error uses bounded retry');
reload.engine.toggle(); // explicit retry supersedes pending network retry
assert.equal([...reload.timers.values()].some(t=>t.delay===2000),false);
reload.emit('playing');
reload.audio.paused=true; reload.emit('pause');
assert.equal(reload.engine.state().wanted,false,'system media pause is respected');
const n=fixture(); n.engine.configure({...schedule,start:'23:00',stop:'07:00'}); n.emit('playing');
n.at(23); n.emit('playing'); n.at(1,0,21);
assert.equal(n.engine.state().playing,true,'overnight schedule survives midnight');
n.at(7,0,21); assert.equal(n.engine.state().wanted,false);
const legacy=fixture(null,true); legacy.engine.toggle();
const directMp3='http://icecast-rian.cdnvideo.ru/voicerus';
assert.equal(legacy.audio.plays.at(-1),directMp3,'old iOS uses the direct MP3 confirmed smooth on the actual device');
legacy.emit('playing'); legacy.engine.setSpeaking(true); legacy.engine.setSpeaking(false);
assert.equal(legacy.audio.plays.at(-1),directMp3,'speech pause/resume retains the compatible transport');
legacy.emit('playing');
const legacyPlays=legacy.audio.plays.length;
legacy.emit('waiting'); legacy.emit('playing'); legacy.at(8,1); legacy.events.get('pageshow')();
assert.equal(legacy.audio.plays.length,legacyPlays,'brief buffering and clock ticks do not reload a healthy direct stream');
const legacyAlarm=fixture(schedule,true); legacyAlarm.engine.configure(schedule); legacyAlarm.emit('playing'); legacyAlarm.at(8);
assert.equal(legacyAlarm.audio.plays.at(-1),directMp3,'the daily alarm uses the same direct MP3 as manual playback');
const secure=fixture(null,true,'https:'); secure.engine.toggle();
assert.equal(secure.audio.plays.at(-1),'/api/radio/sputnik','HTTPS pages never select an insecure external source');
for(const x of [f,reload,n,legacy,legacyAlarm,secure]) { x.engine.destroy(); assert.equal(x.timers.size,0); assert.equal(x.handlers.size,0); assert.equal(x.events.size,0); }
console.log('PASS: radio gesture activation, local daily and overnight scheduling, manual override, speech pause/resume, network retry and cleanup');
