/* Озвучка Ирины и предупреждения на планшете (Lite, ES5 для iOS 9).
 *   DPLiteAlerts.init({ onSpeaking: function (busy) {} });   DPLiteAlerts.onMessage(msg);
 * Агент присылает сообщения speech (WAV для проигрывания) и alert (баннер со звуком). Звук разрешает первое касание экрана.
 */
(function (global) {
  'use strict';
  var doc = global.document, queue = [], audio = null, busy = false, unlocked = false, opts = {}, box = null, watchdog = null;
  var COLORS = { info: '#3a6ea5', warning: '#d6a21a', critical: '#d9434d' };

  function wavUri(freq, ms, volume) {
    var rate = 11025, n = Math.floor(rate * ms / 1000), bytes = [], i, s;
    function u32(v) { bytes.push(v & 255, (v >> 8) & 255, (v >> 16) & 255, (v >> 24) & 255); }
    function u16(v) { bytes.push(v & 255, (v >> 8) & 255); }
    bytes.push(82, 73, 70, 70); u32(36 + n * 2); bytes.push(87, 65, 86, 69, 102, 109, 116, 32); u32(16); u16(1); u16(1); u32(rate); u32(rate * 2); u16(2); u16(16);
    bytes.push(100, 97, 116, 97); u32(n * 2);
    for (i = 0; i < n; i++) {
      var fade = Math.min(1, i / 300, (n - i) / 600);
      s = Math.round(Math.sin(2 * Math.PI * freq * i / rate) * 32767 * volume * fade); if (s < 0) s += 65536;
      u16(s);
    }
    var text = '';
    for (i = 0; i < bytes.length; i++) text += String.fromCharCode(bytes[i]);
    return 'data:audio/wav;base64,' + global.btoa(text);
  }
  var BEEPS = null;
  function beep(level) {
    if (!BEEPS) BEEPS = { info: wavUri(880, 180, 0.5), warning: wavUri(660, 320, 0.6), critical: wavUri(990, 700, 0.8) };
    return BEEPS[level] || BEEPS.info;
  }

  function ensureAudio() {
    if (audio) return;
    audio = doc.createElement('audio'); audio.setAttribute('playsinline', ''); audio.setAttribute('aria-hidden', 'true'); audio.preload = 'auto';
    doc.body.appendChild(audio);
    audio.addEventListener('ended', next, false);
    audio.addEventListener('error', function () { if (busy) next(); }, false);
  }
  function unlock() {
    if (unlocked) return;
    ensureAudio();
    try {
      audio.src = '/radio-silence.wav';
      var p = audio.play(); unlocked = true;
      if (p && p.then) p.then(function () {}, function () { unlocked = false; });
    } catch (e) { unlocked = false; }
  }
  function setBusy(value) { if (busy !== value) { busy = value; if (opts.onSpeaking) opts.onSpeaking(value); } }
  function next() {
    global.clearTimeout(watchdog); watchdog = null;
    if (!queue.length) { setBusy(false); return; }
    var item = queue.shift();
    ensureAudio(); setBusy(true);
    try {
      audio.src = item.url;
      var p = audio.play();
      if (p && p.then) p.then(function () {}, function () { next(); });
    } catch (e) { next(); return; }
    watchdog = global.setTimeout(next, 90000);          // зависший ролик не должен блокировать очередь
  }
  function enqueue(url, front) { if (front) queue.unshift({ url: url }); else queue.push({ url: url }); if (!busy) next(); }

  function container() {
    if (box) return box;
    box = doc.createElement('div'); box.id = 'liteAlerts';
    box.style.cssText = 'position:fixed;left:12px;right:12px;top:12px;z-index:40;max-width:640px;margin:0 auto;pointer-events:none';
    doc.body.appendChild(box); return box;
  }
  function banner(level, title, text, sticky) {
    var b = doc.createElement('div'), color = COLORS[level] || COLORS.info, h, p;
    b.style.cssText = 'pointer-events:auto;margin-bottom:8px;padding:14px 16px;border-radius:10px;border-left:8px solid ' + color + ';background:rgba(24,26,31,.96);color:#f4f3f5;font:16px/1.35 "Helvetica Neue",Helvetica,Arial,sans-serif;box-shadow:0 8px 24px rgba(0,0,0,.5)';
    if (title) { h = doc.createElement('div'); h.style.cssText = 'font-weight:bold;font-size:18px;margin-bottom:4px'; h.textContent = title; b.appendChild(h); }
    if (text) { p = doc.createElement('div'); p.style.cssText = 'color:#d0d3da'; p.textContent = text; b.appendChild(p); }
    function close() { if (b.parentNode) b.parentNode.removeChild(b); }
    b.addEventListener('click', close, false);
    b.addEventListener('touchend', function (e) { e.preventDefault(); close(); }, false);
    var c = container(); c.appendChild(b);
    while (c.childNodes.length > 3) c.removeChild(c.firstChild);
    if (!sticky) global.setTimeout(close, 15000);
  }

  function onMessage(msg) {
    if (msg.type === 'speech' && msg.url) {
      if (msg.text) banner('info', 'Фродо', msg.text, false);
      enqueue(msg.url, false);
    } else if (msg.type === 'alert') {
      banner(msg.level, msg.title, msg.text, msg.level === 'critical');
      enqueue(beep(msg.level), true);
    }
  }
  function init(options) {
    opts = options || {};
    ['touchend', 'click', 'keydown'].forEach(function (name) { doc.addEventListener(name, unlock, true); });
  }
  global.DPLiteAlerts = { init: init, onMessage: onMessage, unlock: unlock, test: function () { onMessage({ type: 'alert', level: 'info', title: 'Проверка', text: 'Предупреждения работают' }); } };
})(window);
