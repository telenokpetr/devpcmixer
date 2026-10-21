import vm from 'node:vm';
import assert from 'node:assert/strict';
import { readFileSync, existsSync } from 'node:fs';

const script = readFileSync(new URL('../../panel/public/speaking-clock.js', import.meta.url), 'utf8');
function fixture(start = new Date(2026, 9, 20, 7, 59, 59), sharedStorage = new Map(), pendingResume = false) {
  let time = start.getTime(), serial = 0;
  const timers = new Map(), events = new Map(), docEvents = new Map(), played = [], sources = [], states = [];
  const document = { hidden: false, addEventListener: (n, f) => docEvents.set(n, f), removeEventListener: n => docEvents.delete(n) };
  class ClockDate extends Date { constructor(...args) { super(...(args.length ? args : [time])); } static now() { return time; } }
  class LegacyAudioContext {
    state = 'running'; sampleRate = 24000; destination = {};
    constructor() {
      if (pendingResume) { this.state = 'suspended'; this.resume = () => ({then() {}}); }
    }
    createBuffer() { return { silent: true }; }
    createBufferSource() {
      const audioContext = this;
      const source = { connect() {}, stop() { source.stopped = true; }, start() { if (source.buffer.silent && pendingResume) audioContext.state = 'running'; if (!source.buffer.silent) { played.push(source.buffer.id); sources.push(source); } } };
      return source;
    }
    decodeAudioData(response, done) { done(response); }
    close() { this.state = 'closed'; }
  }
  class Xhr {
    open(_method, url) { this.id = url.match(/speech\/(.*)\.mp3/)[1]; }
    send() { this.status = 200; this.response = { id: this.id }; this.onload(); }
    abort() { this.onabort?.(); }
  }
  const window = { document, webkitAudioContext: LegacyAudioContext, XMLHttpRequest: Xhr,
    localStorage: { getItem: k => sharedStorage.get(k) ?? null, setItem: (k, v) => sharedStorage.set(k, v) },
    addEventListener: (n, f) => events.set(n, f), removeEventListener: n => events.delete(n) };
  vm.runInNewContext(script, { window, Date: ClockDate, setTimeout(fn, delay) { timers.set(++serial, { fn, at: time + delay }); return serial; }, clearTimeout(id) { timers.delete(id); } });
  const api = window.DeckPanelSpeakingClock, engine = api.create({ onChange: s => states.push(s) });
  return { api, engine, events, docEvents, played, timers, document, sharedStorage,
    advance(date) { time = date.getTime(); for (const [id, timer] of [...timers]) if (timer.at <= time) { timers.delete(id); timer.fn(); } },
    finish() { let guard = 0; while (sources.length && ++guard < 100) { const source = sources.shift(); if (!source.stopped) source.onended?.(); } },
  };
}

const f = fixture();
const weather = { temperature: -5, feelsLike: -9, windSpeed: 3.2, humidity: 78, condition: 'CLEAR', updatedAt: new Date(2026, 9, 20, 7, 55).toISOString() };
f.engine.setWeather(weather);
assert.deepEqual(f.played, [], 'no sound before a user gesture, including saved-enabled preferences');
f.engine.toggle();
assert.equal(f.engine.state().ready, true, 'legacy webkitAudioContext unlocks synchronously without Promise/resume APIs');
f.advance(new Date(2026, 9, 20, 8, 0, 0, 10));
const firstLanguage = f.api.language(new Date(2026, 9, 20, 8));
assert.equal(f.played[0], firstLanguage + '/h8');
f.finish();
assert.deepEqual(f.played.map(x => x.split('/')[1]), ['h8','weather','clear','temperature','minus','n5','feels','minus','n9','wind','n3','point','n2','humidity','n78']);
const count = f.played.length;
f.events.get('focus')(); f.events.get('pageshow')();
assert.equal(f.played.length, count, 'no repeats on focus/resume in the same hour');
f.advance(new Date(2026, 9, 20, 9, 0, 0, 10)); f.finish();
assert.equal(f.played.at(-1), (firstLanguage === 'en' ? 'es' : 'en') + '/h9', 'adjacent hours alternate');
assert.equal(f.played.length, count + 1, 'ordinary hours announce time only');
f.advance(new Date(2026, 9, 20, 20, 0, 0, 10)); f.finish();
assert.deepEqual(f.played.slice(-2), [firstLanguage + '/h20', firstLanguage + '/unavailable'], '20:00 includes weather, with stale data explicitly unavailable');
f.advance(new Date(2026, 9, 20, 22, 0, 0, 10)); f.finish();
assert.equal(f.played.at(-1), firstLanguage + '/h22', '22:00 is included');
const beforeNight = f.played.length;
f.advance(new Date(2026, 9, 20, 23, 0, 0, 10)); f.advance(new Date(2026, 9, 21, 7, 0, 0, 10));
assert.equal(f.played.length, beforeNight, 'night and 07:00 are silent');
f.advance(new Date(2026, 9, 21, 8, 0, 0, 10)); f.finish();
assert.equal(f.played[beforeNight].split('/')[0], firstLanguage === 'es' ? 'en' : 'es', 'language parity reverses the next calendar day');
const beforeLate = f.played.length;
f.advance(new Date(2026, 9, 21, 12, 4)); f.events.get('focus')();
assert.equal(f.played.length, beforeLate, 'waking late does not replay missed hours');
f.engine.toggle();
f.advance(new Date(2026, 9, 21, 13, 0, 0, 10));
assert.equal(f.played.length, beforeLate, 'disabled means silent');
f.engine.destroy();
assert.equal(f.timers.size, 0); assert.equal(f.events.size, 0); assert.equal(f.docEvents.size, 0);

const shared = new Map();
const a = fixture(new Date(2026, 9, 20, 11, 59), shared), b = fixture(new Date(2026, 9, 20, 11, 59), shared);
a.engine.toggle(); b.engine.toggle(); a.advance(new Date(2026,9,20,12,0,0,10)); b.advance(new Date(2026,9,20,12,0,0,10));
assert.equal(a.played.length + b.played.length, 1, 'two tabs on the same origin do not announce twice');
a.finish(); b.finish(); a.engine.destroy(); b.engine.destroy();

const p = fixture(new Date(2026, 9, 20, 23, 30));
p.engine.preview(); p.finish(); p.engine.preview(); p.finish();
assert.deepEqual(p.played, ['en/h12', 'es/h12'], 'explicit preview plays both languages outside automatic hours');
assert.ok(!p.sharedStorage.has('dp.speakingClock.last'), 'preview does not consume a scheduled hour');
assert.deepEqual(Array.from(p.api.weatherClips({ temperature: 0, feelsLike: 0, windSpeed: 0, humidity: 0 }, Date.now(), Date.now())), ['weather','temperature','n0','feels','n0','wind','n0','humidity','n0'], 'zero values remain valid');
assert.equal(p.api.weatherClips({ temperature: 9, forecastAt: new Date().toISOString() }, Date.now(), Date.now())[0], 'forecast', 'RP5 predictions are announced as forecasts');
p.engine.destroy();

const boundary = fixture();
boundary.engine.preview();
boundary.advance(new Date(2026,9,20,8,0,0,10)); boundary.finish();
assert.ok(boundary.played[1].endsWith('/h8'), 'a manual preview cannot suppress the next hourly announcement');
boundary.engine.destroy();

const manifestPath = new URL('../../panel/public/speech/manifest.json', import.meta.url);
const pendingResume = fixture(new Date(2026,9,20,23,30),new Map(),true);
pendingResume.engine.preview(); pendingResume.finish();
assert.equal(pendingResume.engine.state().ready,true,'legacy resume promise cannot hide an already running context');
assert.deepEqual(pendingResume.played,['en/h12'],'preview does not wait forever for a legacy resume promise');
pendingResume.engine.destroy();
if (existsSync(manifestPath)) {
  const manifest = JSON.parse(readFileSync(manifestPath, 'utf8'));
  for (const [language, entry] of Object.entries(manifest.languages)) for (const clip of Object.keys(entry.clips)) assert.ok(existsSync(new URL(`../../panel/public/speech/${language}/${clip}.mp3`, import.meta.url)), `${language}/${clip} asset missing`);
}
console.log('PASS: hourly local-time schedule, daily language reversal, weather, iOS 9 gesture unlock, no backlog/duplicates, preview and cleanup');
