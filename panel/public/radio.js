/* Device-local live radio and daily alarm. ES5 for iPad 2 / iOS 9. */
(function (global) {
  'use strict';
  var KEY = 'dp.radio.sputnik.schedule';
  function minutes(value) {
    if (!/^([01][0-9]|2[0-3]):[0-5][0-9]$/.test(value || '')) return null;
    return Number(value.slice(0, 2)) * 60 + Number(value.slice(3));
  }
  // Станции фиксированы и совпадают с белым списком агента (RadioStream.cs); адрес берётся по идентификатору
  var STATIONS = [['sputnik', 'Sputnik'], ['record', 'Радио Рекорд'], ['russian', 'Русское радио'], ['europa', 'Европа Плюс'], ['retro', 'Ретро FM'],
    ['dfm', 'DFM'], ['maximum', 'Maximum'], ['hitfm', 'Хит FM'], ['dorozhnoe', 'Дорожное радио'], ['chanson', 'Шансон'], ['nashe', 'НАШЕ Радио']];
  function knownStation(id) { for (var i = 0; i < STATIONS.length; i++) if (STATIONS[i][0] === id) return true; return false; }
  var DURATION = 60; // радио играет ровно час с времени включения
  function validate(value) { return !!value && typeof value.enabled === 'boolean' && minutes(value.start) !== null && (value.station === undefined || knownStation(value.station)); }
  function normalize(value) {
    var end = (minutes(value.start) + DURATION) % 1440, pad = function (n) { return (n < 10 ? '0' : '') + n; };
    return { enabled: value.enabled, start: value.start, station: knownStation(value.station) ? value.station : 'sputnik', stopEnabled: true, stop: pad(Math.floor(end / 60)) + ':' + pad(end % 60) };
  }
  function phase(date, config) {
    var m = date.getHours() * 60 + date.getMinutes(), start = minutes(config.start), stop = minutes(config.stop);
    var day = new Date(date.getFullYear(), date.getMonth(), date.getDate());
    if (m < start) day.setDate(day.getDate() - 1);
    var active = !config.stopEnabled || (stop > start ? m >= start && m < stop : m >= start || m < stop);
    return { key: day.getFullYear() + '-' + day.getMonth() + '-' + day.getDate() + ':' + active, active: active };
  }
  function create(options) {
    options = options || {};
    var storage; try { storage = options.storage || global.localStorage; } catch (e) {}
    var config = normalize({ enabled: true, start: '08:00', station: 'sputnik' });
    try { var saved = JSON.parse(storage.getItem(KEY)); if (validate(saved)) config = normalize(saved); } catch (e) {}
    var audio = options.audio || global.document.createElement('audio');
    var legacySafari = /iP(?:ad|hone|od).*OS [5-9]_/.test((global.navigator && global.navigator.userAgent) || '');
    // Direct Icecast MP3 is confirmed smooth on the real iPad 2; the HLS
    // alternative stalls there. HTTP avoids its unsupported TLS chains.
    // HTTPS pages retain the same-origin relay to avoid mixed content.
    var directUrl = 'http://icecast-rian.cdnvideo.ru/voicerus';
    function streamUrl() { return options.url || (config.station === 'sputnik' && legacySafari && global.location && global.location.protocol === 'http:' ? directUrl : '/api/radio/' + config.station); }
    audio.preload = 'none'; audio.setAttribute('playsinline', '');
    // Keep one connected media element for old standalone WebKit. Reuse it for
    // both the unlock sound and the live stream rather than replacing players.
    if (!options.audio) { audio.setAttribute('aria-hidden', 'true'); global.document.body.appendChild(audio); }
    var ready = false, wanted = false, playing = false, waiting = false, speaking = false, error = '';
    var destroyed = false, priming = false, source = '', generation = 0, retries = 0, retry = null, watchdog = null, lastState = '';
    var listeners = [], previous = phase(now(), config).key;
    function now() { return options.now ? options.now() : new Date(); }
    function state() { return { ready: ready, wanted: wanted, playing: playing, waiting: waiting, speaking: speaking, error: error,
      schedule: { enabled: config.enabled, start: config.start, station: config.station, stopEnabled: config.stopEnabled, stop: config.stop } }; }
    function notify() { var value = state(), key = JSON.stringify(value); if (key !== lastState) { lastState = key; if (options.onChange) options.onChange(value); } }
    function clearTimers() { global.clearTimeout(retry); global.clearTimeout(watchdog); retry = watchdog = null; }
    function release() {
      generation++; clearTimers(); priming = false; source = ''; playing = waiting = false;
      audio.pause(); audio.removeAttribute('src'); audio.load();
    }
    function failure(reason, token) {
      if (destroyed || token !== generation) return;
      var blocked = reason && reason.name === 'NotAllowedError';
      release();
      if (blocked) { ready = false; error = 'Нажми ▶, чтобы разрешить звук'; }
      else if (wanted && !speaking && retries < 3) {
        error = 'Восстанавливаю эфир…'; waiting = true;
        retry = global.setTimeout(function () { retry = null; apply(); }, [2000, 5000, 10000][retries++]);
      } else error = 'Эфир недоступен. Нажми ▶ для повтора';
      notify();
    }
    function play(url, silent) {
      clearTimers(); var token = ++generation;
      priming = silent; source = url; waiting = !silent; playing = false; error = '';
      audio.src = url;
      // Must stay synchronous inside the original touchend on old WebKit.
      try {
        // Safari 9 does not reliably select a new resource after load(empty).
        // Select it explicitly in the same user gesture before requesting play.
        audio.preload = 'auto'; audio.load();
        var result = audio.play();
        if (result && result.then) result.then(function () {}, function (e) { failure(e, token); });
        watchdog = global.setTimeout(function () { failure(null, token); }, /\.m3u8(?:\?|$)/.test(url) ? 30000 : 15000);
      } catch (e) { failure(e, token); }
      notify();
    }
    function apply() {
      if (destroyed) return;
      if (!wanted || speaking) { release(); notify(); return; }
      if (!ready) { error = 'Нажми ▶, чтобы разрешить звук'; notify(); return; }
      if (!source) play(streamUrl(), false);
    }
    function activate() {
      ready = true; retries = 0; error = '';
      if (wanted && !speaking) apply();
      else play('/radio-silence.wav', true);
    }
    function tick() {
      if (destroyed) return;
      var current = phase(now(), config);
      if (current.key !== previous) {
        previous = current.key;
        if (config.enabled) { wanted = current.active; retries = 0; error = ''; apply(); }
      }
    }
    function on(name, fn) { audio.addEventListener(name, fn, false); listeners.push([name, fn]); }
    on('playing', function () {
      if (!source || destroyed) return;
      global.clearTimeout(watchdog); watchdog = null;
      if (priming) { release(); ready = true; apply(); return; }
      playing = true; waiting = false; retries = 0; error = ''; notify();
    });
    on('waiting', function () {
      if (!wanted || priming || speaking || !source || destroyed) return;
      playing = false; waiting = true; notify();
      if (!watchdog) { var token = generation; watchdog = global.setTimeout(function () { failure(null, token); }, /\.m3u8(?:\?|$)/.test(source) ? 30000 : 15000); }
    });
    on('error', function () { if (source && !destroyed) failure(audio.error, generation); });
    on('ended', function () { if (source && !priming) failure(null, generation); });
    on('pause', function () {
      // External interruption (lock-screen pause, phone call) is respected.
      if (source && audio.paused && !priming && !speaking && !audio.ended && !destroyed) { wanted = false; release(); notify(); }
    });
    var timer = global.setInterval(tick, 1000);
    // Звук разрешается первым касанием экрана: после перезапуска страницы расписание снова может включить радио само
    function unlock() { if (destroyed || ready || !config.enabled) return; activate(); }
    ['touchend', 'click', 'keydown'].forEach(function (name) { global.document.addEventListener(name, unlock, true); });
    function resume() { tick(); }
    global.addEventListener('pageshow', resume, false);
    global.document.addEventListener('visibilitychange', resume, false);
    notify();
    return {
      state: state,
      toggle: function () {
        if (wanted && ready && !error) { wanted = false; release(); notify(); }
        else { wanted = true; release(); activate(); }
      },
      configure: function (value) {
        if (!validate(value)) return false;
        var changed = value.station !== undefined && value.station !== config.station;
        config = normalize(value);
        try { storage.setItem(KEY, JSON.stringify(config)); } catch (e) {}
        previous = phase(now(), config).key;
        // Enabling an alarm does not start yesterday's broadcast. Prime the same
        // media element silently now, then start at the next local boundary.
        if (config.enabled && !ready) activate();
        if (changed && wanted && ready) { release(); apply(); }
        notify(); return true;
      },
      setSpeaking: function (value) {
        value = !!value; if (speaking === value) return;
        speaking = value; apply();
      },
      destroy: function () {
        destroyed = true; release(); global.clearInterval(timer);
        listeners.forEach(function (pair) { audio.removeEventListener(pair[0], pair[1], false); });
        if (!options.audio && audio.parentNode) audio.parentNode.removeChild(audio);
        ['touchend', 'click', 'keydown'].forEach(function (name) { global.document.removeEventListener(name, unlock, true); });
        global.removeEventListener('pageshow', resume, false); global.document.removeEventListener('visibilitychange', resume, false);
      }
    };
  }
  global.DeckPanelRadio = { create: create, validate: validate, phase: phase, stations: STATIONS };
})(window);
