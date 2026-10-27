/* Озвучка Ирины и предупреждения на планшете (Lite, ES5 для iOS 9).
 *   DPLiteAlerts.init({ onSpeaking: function (busy) {} });   DPLiteAlerts.onMessage(msg);
 * Агент присылает сообщения speech (WAV для проигрывания) и alert (баннер со звуком). Звук разрешает первое касание экрана.
 */
(function (global) {
  'use strict';
  var doc = global.document, queue = [], audio = null, busy = false, unlocked = false, opts = {}, box = null, watchdog = null;
  var ready = false, pending = [], mark = null, markTimer = null, soundTimer = null, blinkTimer = null;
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
    // «playing» — единственный надёжный признак, что iOS разрешила звук: только тогда сообщаем агенту, что можно присылать озвучку
    audio.addEventListener('playing', function () { if (!ready) { ready = true; announceReady(); } }, false);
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
  function announceReady() { if (ready && opts.send) opts.send({ type: 'speech_ready' }); }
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
    function tap() { close(); if (level !== 'info') { acknowledge(); sendAck(); } }
    b.addEventListener('click', tap, false);
    b.addEventListener('touchend', function (e) { e.preventDefault(); tap(); }, false);
    var c = container(); c.appendChild(b);
    while (c.childNodes.length > 3) c.removeChild(c.firstChild);
    if (!sticky) global.setTimeout(close, 15000);
  }

  // Пока важное предупреждение не подтверждено: жёлтый «!» мигает на экране раз в 10 секунд и раз в минуту звучит сигнал.
  // Подтверждение: касание баннера или места, где мигает знак.
  function sendAck() { if (opts.send) opts.send({ type: 'alert_ack' }); }
  function ensureMark() {
    if (mark) return mark;
    mark = doc.createElement('div'); mark.id = 'liteAlertMark'; mark.setAttribute('role', 'button'); mark.setAttribute('aria-label', 'Непрочитанное предупреждение: коснитесь, чтобы подтвердить');
    mark.style.cssText = 'position:fixed;left:16px;bottom:16px;z-index:41;width:56px;height:56px;border-radius:28px;background:#f2c200;color:#1a1500;font:bold 38px/56px Helvetica,Arial,sans-serif;text-align:center;box-shadow:0 0 18px rgba(242,194,0,.8);opacity:.3;display:none;-webkit-transition:opacity .15s;transition:opacity .15s;cursor:pointer';
    mark.textContent = '!';
    mark.addEventListener('click', function () { acknowledge(); sendAck(); }, false);
    mark.addEventListener('touchend', function (e) { e.preventDefault(); acknowledge(); sendAck(); }, false);
    doc.body.appendChild(mark); return mark;
  }
  function flash() {
    if (!pending.length) return;
    var m = ensureMark(), n = 0;
    global.clearInterval(blinkTimer);
    blinkTimer = global.setInterval(function () {                // около двух секунд морганий
      m.style.opacity = n % 2 === 0 ? '1' : '0.15'; n++;
      if (n > 5) { global.clearInterval(blinkTimer); blinkTimer = null; m.style.opacity = '.3'; }
    }, 350);
  }
  function startReminders() {
    if (markTimer) return;
    ensureMark().style.display = 'block';      // невидимый между морганиями, но касание по нему подтверждает предупреждение
    flash();
    markTimer = global.setInterval(flash, 10000);
    soundTimer = global.setInterval(function () { if (pending.length) enqueue(beep('warning'), false); }, 60000);
  }
  function acknowledge() {
    pending = [];
    global.clearInterval(markTimer); global.clearInterval(soundTimer); global.clearInterval(blinkTimer);
    markTimer = soundTimer = blinkTimer = null;
    if (mark) { mark.style.opacity = '.3'; mark.style.display = 'none'; }
    if (box) while (box.firstChild) box.removeChild(box.firstChild);
  }

  function onMessage(msg) {
    if (msg.type === 'speech' && msg.url) {
      if (msg.text) banner('info', 'Фродо', msg.text, false);
      enqueue(msg.url, false);
    } else if (msg.type === 'alert_ack') {
      acknowledge();                                  // отключено на другом устройстве или голосом
    } else if (msg.type === 'alert') {
      banner(msg.level, msg.title, msg.text, msg.level === 'critical');
      enqueue(beep(msg.level), true);
      if (msg.level !== 'info') { pending.push(msg.id || String(pending.length)); startReminders(); }
    }
  }
  function init(options) {
    opts = options || {};
    ['touchend', 'click', 'keydown'].forEach(function (name) { doc.addEventListener(name, unlock, true); });
  }
  global.DPLiteAlerts = { init: init, reannounce: announceReady, onMessage: onMessage, unlock: unlock, acknowledge: acknowledge, pendingCount: function () { return pending.length; }, test: function () { onMessage({ type: 'alert', level: 'info', title: 'Проверка', text: 'Предупреждения работают' }); } };
})(window);
