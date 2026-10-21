/* Offline bilingual hourly clock. ES5, shared by the full panel and iOS 9 Lite. */
(function (global) {
  'use strict';
  var DAY = 86400000, ENABLED = 'dp.speakingClock.enabled', LAST = 'dp.speakingClock.last';
  function language(date) {
    var day = Math.floor(Date.UTC(date.getFullYear(), date.getMonth(), date.getDate()) / DAY);
    return (day + date.getHours()) % 2 === 0 ? 'es' : 'en';
  }
  function hourKey(date) { return date.getFullYear() + '-' + (date.getMonth() + 1) + '-' + date.getDate() + ':' + date.getHours(); }
  function due(date) { return date.getHours() >= 8 && date.getHours() <= 22 && date.getMinutes() === 0 && date.getSeconds() < 20; }
  function finite(value) { return typeof value === 'number' && isFinite(value); }
  function weatherClips(weather, now, receivedAt) {
    var updated = weather && weather.updatedAt ? Date.parse(weather.updatedAt) : receivedAt;
    if (!weather || !finite(weather.temperature) || !finite(updated) || now - updated > 3 * 3600000 || updated - now > 60000 || Math.abs(Math.round(weather.temperature)) > 100) return ['unavailable'];
    var conditions = { 'CLEAR': 'clear', 'MOSTLY CLEAR': 'mostly-clear', 'CLOUDY': 'cloudy', 'OVERCAST': 'overcast', 'FOG': 'fog', 'DRIZZLE': 'drizzle', 'RAIN': 'rain', 'SNOW': 'snow', 'SHOWERS': 'showers', 'STORM': 'storm' };
    var clips = [weather.forecastAt ? 'forecast' : 'weather'];
    if (conditions[weather.condition]) clips.push(conditions[weather.condition]);
    function number(label, value, signed, decimal) {
      if (!finite(value) || Math.abs(Math.round(value)) > 100 || (!signed && value < 0)) return;
      clips.push(label); value = decimal ? Math.round(value * 10) / 10 : Math.round(value);
      if (value < 0) clips.push('minus');
      value = Math.abs(value);
      clips.push('n' + Math.floor(value));
      var fraction = Math.round((value - Math.floor(value)) * 10);
      if (fraction) clips.push('point', 'n' + fraction);
    }
    number('temperature', weather.temperature, true);
    number('feels', weather.feelsLike, true);
    number('wind', weather.windSpeed, false, true);
    number('humidity', weather.humidity, false);
    return clips;
  }

  function create(options) {
    options = options || {};
    var storage = options.storage, doc = global.document;
    if (!storage) { try { storage = global.localStorage; } catch (e) {} }
    function get(key) { try { return storage.getItem(key); } catch (e) { return null; } }
    function put(key, value) { try { storage.setItem(key, value); } catch (e) {} }
    var enabled = get(ENABLED) !== '0', context = null, unlocked = false, error = '', speaking = false;
    var timer = null, destroyed = false, generation = 0, source = null, requests = [], cache = {}, order = [];
    var pending = {}, weather = null, weatherAt = 0, last = get(LAST), pendingHour = null, lastState = '', previewLanguage = 'es';
    var base = options.baseUrl || '/speech/';
    function now() { return options.now ? options.now() : new Date(); }
    function ready() { return unlocked && context && (!context.state || context.state === 'running'); }
    function state() { return { enabled: enabled, ready: !!ready(), speaking: speaking, error: error }; }
    function notify() {
      var value = state(), key = JSON.stringify(value);
      if (key !== lastState) { lastState = key; if (options.onChange) options.onChange(value); }
    }
    function load(id, done) {
      if (cache[id]) { done(null, cache[id]); return; }
      if (pending[id]) { pending[id].push(done); return; }
      if (!context) { done(new Error('Сначала разреши звук')); return; }
      pending[id] = [done];
      var xhr = new global.XMLHttpRequest(), finished = false;
      requests.push(xhr);
      function finish(failure, buffer) {
        if (finished) return; finished = true;
        var index = requests.indexOf(xhr); if (index >= 0) requests.splice(index, 1);
        var callbacks = pending[id] || []; delete pending[id];
        if (destroyed) return;
        if (buffer) {
          cache[id] = buffer; order.push(id);
          while (order.length > 32) delete cache[order.shift()];
        }
        callbacks.forEach(function (fn) { fn(failure, buffer); });
      }
      xhr.open('GET', base + id + '.mp3?v=1', true); xhr.responseType = 'arraybuffer'; xhr.timeout = 15000;
      xhr.onload = function () {
        if (xhr.status !== 200) { finish(new Error('Не удалось загрузить озвучку')); return; }
        try { context.decodeAudioData(xhr.response, function (buffer) { finish(null, buffer); }, function () { finish(new Error('Не удалось прочитать озвучку')); }); }
        catch (e) { finish(e); }
      };
      xhr.onerror = xhr.ontimeout = function () { finish(new Error('Озвучка недоступна — проверь подключение к ПК')); };
      xhr.onabort = function () { finish(new Error('Загрузка отменена')); };
      xhr.send();
    }
    function stop() {
      generation++; pendingHour = null;
      if (source) { source.onended = null; try { source.stop(0); } catch (e) {} source = null; }
      speaking = false; notify();
    }
    function speak(lang, clips, key) {
      if (!ready()) { notify(); return; }
      stop(); pendingHour = key; error = ''; var token = generation, buffers = [], index = 0;
      function loaded() {
        if (destroyed || token !== generation || !enabled) return;
        if (index === clips.length) {
          if (key && !due(now())) return;
          if (key && (last === key || get(LAST) === key)) return;
          if (key) { last = key; put(LAST, key); }
          speaking = true; notify(); play(0); return;
        }
        load(lang + '/' + clips[index++], function (failure, buffer) {
          if (token !== generation || destroyed) return;
          if (failure) { pendingHour = null; error = failure.message; speaking = false; notify(); return; }
          buffers.push(buffer); loaded();
        });
      }
      function play(i) {
        if (destroyed || token !== generation || !enabled) return;
        if (i === buffers.length) { source = null; speaking = false; notify(); return; }
        if (!ready()) { speaking = false; notify(); return; }
        source = context.createBufferSource(); source.buffer = buffers[i]; source.connect(context.destination);
        source.onended = function () { play(i + 1); };
        try { source.start(0); } catch (e) { error = 'Нажми «Включить голос», чтобы разрешить звук'; speaking = false; notify(); }
      }
      loaded();
    }
    function plan(date) {
      var hour = date.getHours(), clips = ['h' + hour];
      if (hour === 8 || hour === 20) clips = clips.concat(weatherClips(weather, date.getTime(), weatherAt));
      return clips;
    }
    function warm() {
      if (!ready() || !enabled) return;
      var next = now(); next.setHours(next.getHours() + 1, 0, 0, 0);
      if (next.getHours() < 8 || next.getHours() > 22) return;
      var lang = language(next);
      plan(next).forEach(function (clip) { load(lang + '/' + clip, function () {}); });
    }
    function tick() {
      clearTimeout(timer); timer = null;
      if (destroyed) return;
      var date = now();
      if (enabled && ready() && !doc.hidden && !doc.webkitHidden && due(date)) {
        var key = hourKey(date);
        if (last !== key && get(LAST) !== key && pendingHour !== key) speak(language(date), plan(date), key);
      }
      if (enabled && date.getMinutes() >= 55) warm();
      notify();
      // Align to the next minute, including the exact hour; no per-frame work.
      timer = setTimeout(tick, 60000 - date.getTime() % 60000 + 10);
    }
    function activate(done) {
      enabled = true; put(ENABLED, '1'); error = '';
      try {
        var completed = false;
        var complete = function () {
          if (destroyed || completed) return;
          notify();
          if (!ready()) return;
          completed = true; warm(); if (done) done();
        };
        var AudioContext = global.AudioContext || global.webkitAudioContext;
        if (!AudioContext) throw new Error('Этот браузер не поддерживает озвучку');
        if (!context) context = new AudioContext();
        context.onstatechange = function () { notify(); complete(); };
        // iOS 9 requires this source to start synchronously inside the user's tap.
        var silent = context.createBufferSource(); silent.buffer = context.createBuffer(1, 1, context.sampleRate); silent.connect(context.destination); silent.onended = complete; silent.start(0);
        unlocked = true;
        var resumed = context.resume ? context.resume() : null;
        if (resumed && resumed.then) resumed.then(complete, function () {
          if (ready()) { complete(); return; }
          unlocked = false; error = 'Не удалось разрешить звук. Нажми «Включить голос» ещё раз'; notify();
        });
        complete();
      } catch (e) { unlocked = false; error = e.message; notify(); }
    }
    function toggle() {
      if (!enabled || !ready() || error) { activate(); return; }
      enabled = false; put(ENABLED, '0'); stop(); notify();
    }
    function preview() {
      activate(function () { previewLanguage = previewLanguage === 'en' ? 'es' : 'en'; speak(previewLanguage, ['h12'], null); });
    }
    function updateWeather(value) { weather = value; weatherAt = now().getTime(); if (enabled && ready() && now().getMinutes() >= 55) warm(); }
    function storageChanged(event) {
      if (event.key === LAST) last = event.newValue;
      if (event.key === ENABLED) { enabled = event.newValue !== '0'; if (!enabled) stop(); notify(); }
    }
    var events = ['pageshow', 'focus'];
    events.forEach(function (name) { global.addEventListener(name, tick, false); });
    doc.addEventListener('visibilitychange', tick, false); doc.addEventListener('webkitvisibilitychange', tick, false);
    global.addEventListener('storage', storageChanged, false);
    // Озвучка включена по умолчанию: звук разрешается первым касанием экрана
    function unlock() { if (destroyed || !enabled || ready()) return; activate(); }
    ['touchend', 'click', 'keydown'].forEach(function (name) { doc.addEventListener(name, unlock, true); });
    tick();
    return { toggle: toggle, preview: preview, state: state, setWeather: updateWeather,
      destroy: function () {
        destroyed = true; stop(); clearTimeout(timer); requests.slice().forEach(function (xhr) { xhr.abort(); });
        events.forEach(function (name) { global.removeEventListener(name, tick, false); });
        doc.removeEventListener('visibilitychange', tick, false); doc.removeEventListener('webkitvisibilitychange', tick, false);
        global.removeEventListener('storage', storageChanged, false);
        ['touchend', 'click', 'keydown'].forEach(function (name) { doc.removeEventListener(name, unlock, true); });
        if (context && context.close) context.close(); cache = {}; pending = {};
      }
    };
  }
  global.DeckPanelSpeakingClock = { create: create, language: language, due: due, weatherClips: weatherClips };
})(window);
