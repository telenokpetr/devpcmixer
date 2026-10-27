/* Полноэкранные настройки для Lite (ES5, iOS 9): те же разделы, что в обычной панели.
 *   DPLiteSettings.init({ send: fn, getMixer: fn, getSnapshot: fn, onClose: fn });  DPLiteSettings.onMessage(msg);
 * Разделы «Часы и заставка», «Голос», «Радио», «Оформление» живут в разметке lite.html (data-sec), остальные строит этот файл.
 */
(function (global) {
  'use strict';
  var ctx = null, state = { settings: null, mic: null, monitors: null, update: null, pair: null, tools: null, assistant: null, assistantAt: 0 }, current = 'general', built = {}, timers = {};
  var SECTIONS = [
    ['general', 'Основное'], ['audio', 'Звук и устройства'], ['mic', 'Микрофон'], ['monitors', 'Мониторы'], ['clock', 'Часы и заставка'],
    ['voice', 'Голос и языки'], ['weather', 'Погода'], ['radio', 'Радио'], ['keys', 'Клавиши и действия'], ['design', 'Оформление'],
    ['profiles', 'Профили и страницы'], ['obs', 'OBS Studio'], ['connect', 'Подключение'], ['assistant', 'Голосовой помощник'], ['schedule', 'Планировщик']
  ];

  function $(id) { return document.getElementById(id); }
  function el(tag, cls, text) { var e = document.createElement(tag); if (cls) e.className = cls; if (text !== undefined) e.textContent = text; return e; }
  function clear(node) { while (node.firstChild) node.removeChild(node.firstChild); }
  function send(o) { if (ctx && ctx.send) ctx.send(o); }
  function later(key, fn, ms) { clearTimeout(timers[key]); timers[key] = setTimeout(fn, ms || 150); }
  function sec(name) { return document.querySelector('#liteSettings [data-sec="' + name + '"]'); }

  function button(text, onclick, cls) { var b = el('button', cls || '', text); b.type = 'button'; b.addEventListener('click', onclick, false); return b; }
  function check(text, value, onchange) {
    var l = el('label'), i = el('input'); i.type = 'checkbox'; i.checked = !!value; i.addEventListener('change', function () { onchange(i.checked); }, false);
    l.appendChild(i); l.appendChild(document.createTextNode(text)); return l;
  }
  function field(text, input) { var l = el('label'); l.appendChild(document.createTextNode(text)); l.appendChild(input); return l; }
  function textInput(value, type) { var i = el('input'); i.type = type || 'text'; i.value = value == null ? '' : value; return i; }
  function selectOf(options, value, onchange) {
    var s = el('select'), k, o;
    for (k = 0; k < options.length; k++) { o = el('option', '', options[k][1]); o.value = options[k][0]; s.appendChild(o); }
    s.value = value; if (onchange) s.addEventListener('change', function () { onchange(s.value); }, false); return s;
  }
  function range(min, max, step, value, oninput) {
    var r = el('input'), out = el('span', 'ls-val', String(value));
    r.type = 'range'; r.min = min; r.max = max; r.step = step; r.value = value;
    r.addEventListener('input', function () { out.textContent = r.value; oninput(Number(r.value)); }, false);
    var wrap = el('div', 'ls-range'); wrap.appendChild(r); wrap.appendChild(out); return wrap;
  }
  function card(title) { var c = el('div', 'ls-card'); if (title) c.appendChild(el('h3', '', title)); return c; }
  function note(text) { return el('p', 'ls-note', text); }

  // ---- Основное ----
  function renderGeneral() {
    var box = sec('general'); if (!box) return; clear(box);
    var s = state.settings, u = state.update;
    var c = card('Приложение на ПК');
    if (s) {
      var name = textInput(s.agentName); name.maxLength = 80;
      c.appendChild(field('Название ПК', name));
      c.appendChild(check('Запускать вместе с Windows', s.autoStart, function (v) { s.autoStart = v; send({ type: 'settings_set', section: 'general', value: { agentName: name.value, autoStart: v } }); }));
      c.appendChild(button('Сохранить', function () { send({ type: 'settings_set', section: 'general', value: { agentName: name.value, autoStart: s.autoStart } }); }));
    } else c.appendChild(note('Ожидание данных от агента…'));
    box.appendChild(c);
    var v = card('Версия и обновления');
    v.appendChild(note('DeckPanel ' + (u ? u.current : '—') + '. ' + (u && u.status ? u.status : '')));
    v.appendChild(button('Проверить обновления', function () { send({ type: 'update_check' }); }));
    if (u && u.available) v.appendChild(button('Установить ' + (u.latest || ''), function () { send({ type: 'update_install' }); }));
    var help = el('a', 'ls-link', 'Руководство пользователя'); help.href = '/help.html'; help.target = '_blank'; v.appendChild(help);
    box.appendChild(v);
    var al = s && s.alerts;
    if (al) {
      var ac = card('Предупреждения на планшете');
      [['overheat', 'Перегрев процессора и видеокарты'], ['memory', 'Мало оперативной памяти (выше 95%)'], ['disk', 'Диск C почти заполнен'], ['update', 'Доступно обновление DeckPanel']].forEach(function (item) {
        ac.appendChild(check(item[1], al[item[0]], function (v) {
          al[item[0]] = v;
          send({ type: 'settings_set', section: 'alerts', value: { overheat: al.overheat, memory: al.memory, disk: al.disk, update: al.update } });
        }));
      });
      ac.appendChild(note('Напоминания Фродо и событий календаря приходят всегда.'));
      box.appendChild(ac);
    }
    var n = card('Проверка интернета');
    var inet = s && s.internet;
    if (inet) {
      var host = textInput(inet.providerHost);
      n.appendChild(field('Сервер провайдера', host));
      n.appendChild(check('Проверять каждый час', inet.automatic, function (val) { inet.automatic = val; }));
      n.appendChild(button('Сохранить', function () { send({ type: 'settings_set', section: 'internet', value: { automatic: inet.automatic, providerHost: host.value } }); }));
    }
    box.appendChild(n);
  }

  // ---- Звук и устройства ----
  function renderAudio() {
    var box = sec('audio'); if (!box) return; clear(box);
    var mixer = ctx.getMixer && ctx.getMixer(), devices = mixer && mixer.devices || [];
    var c = card('Основной вывод Windows');
    if (!devices.length) c.appendChild(note('Устройства ещё не получены.'));
    var outs = [], ins = [], i;
    for (i = 0; i < devices.length; i++) (devices[i].flow === 'capture' || devices[i].flow === 'Capture' ? ins : outs).push(devices[i]);
    function list(parent, arr) {
      arr.forEach(function (d) {
        var row = el('div', 'ls-row'), name = el('span', 'ls-name', d.name + (d.isDefault ? ' · основное' : ''));
        row.appendChild(name);
        if (!d.isDefault) row.appendChild(button('Сделать основным', function () { send({ type: 'set_default_device', deviceId: d.id }); }));
        parent.appendChild(row);
      });
    }
    list(c, outs); box.appendChild(c);
    if (ins.length) { var m = card('Микрофоны Windows'); list(m, ins); box.appendChild(m); }
    box.appendChild(note('Громкость и приложения — на главном экране с фейдерами.'));
  }

  // ---- Микрофон ----
  function micCfg() { return state.mic && state.mic.config; }
  function saveMic() { var cfg = micCfg(); if (cfg) later('mic', function () { send({ type: 'mic_config', config: cfg }); }); }
  function renderMic() {
    var box = sec('mic'); if (!box) return; clear(box);
    var cfg = micCfg();
    if (!cfg) { box.appendChild(card('Микрофон')).appendChild(note('Ожидание данных от агента (нужен агент с обработкой микрофона).')); return; }
    var c = card('Обработка микрофона');
    c.appendChild(check('Включить обработку', cfg.enabled, function (v) { cfg.enabled = v; send({ type: 'mic_enable', enabled: v }); }));
    c.appendChild(note((state.mic.status && state.mic.status.message) || ''));
    var inputs = state.mic.inputs || [], opts = [['', 'По умолчанию']], k;
    for (k = 0; k < inputs.length; k++) opts.push([inputs[k].id, inputs[k].name]);
    c.appendChild(field('Вход', selectOf(opts, cfg.inputDeviceId || '', function (v) { cfg.inputDeviceId = v || null; saveMic(); })));
    c.appendChild(field('Усиление входа, дБ', range(-24, 24, 1, Math.round(cfg.inputGainDb), function (v) { cfg.inputGainDb = v; saveMic(); })));
    c.appendChild(field('Усиление выхода, дБ', range(-24, 24, 1, Math.round(cfg.outputGainDb), function (v) { cfg.outputGainDb = v; saveMic(); })));
    c.appendChild(check('Фильтр низких частот', cfg.highPass, function (v) { cfg.highPass = v; saveMic(); }));
    c.appendChild(check('Подавление шума', cfg.denoise.enabled, function (v) { cfg.denoise.enabled = v; saveMic(); }));
    c.appendChild(field('Сила подавления, %', range(0, 100, 5, Math.round(cfg.denoise.strength * (cfg.denoise.strength <= 1 ? 100 : 1)), function (v) { cfg.denoise.strength = cfg.denoise.strength <= 1 ? v / 100 : v; saveMic(); })));
    c.appendChild(check('Шумовой гейт', cfg.gate.enabled, function (v) { cfg.gate.enabled = v; saveMic(); }));
    c.appendChild(field('Порог гейта, дБ', range(-80, 0, 1, Math.round(cfg.gate.thresholdDb), function (v) { cfg.gate.thresholdDb = v; saveMic(); })));
    c.appendChild(check('Эквалайзер', cfg.eq.enabled, function (v) { cfg.eq.enabled = v; saveMic(); }));
    c.appendChild(field('Низкие, дБ', range(-12, 12, 1, Math.round(cfg.eq.lowDb), function (v) { cfg.eq.lowDb = v; saveMic(); })));
    c.appendChild(field('Средние, дБ', range(-12, 12, 1, Math.round(cfg.eq.midDb), function (v) { cfg.eq.midDb = v; saveMic(); })));
    c.appendChild(field('Высокие, дБ', range(-12, 12, 1, Math.round(cfg.eq.highDb), function (v) { cfg.eq.highDb = v; saveMic(); })));
    c.appendChild(check('Компрессор', cfg.compressor.enabled, function (v) { cfg.compressor.enabled = v; saveMic(); }));
    c.appendChild(check('Лимитер', cfg.limiter.enabled, function (v) { cfg.limiter.enabled = v; saveMic(); }));
    box.appendChild(c);
    var p = card('Пресеты');
    ['voice', 'stream', 'podcast', 'off'].forEach(function (name) { p.appendChild(button(name, function () { send({ type: 'mic_preset', name: name }); })); });
    p.appendChild(note('Текущий пресет: ' + (cfg.preset || '—') + '. Полный набор эффектов — в обычной панели.'));
    box.appendChild(p);
  }

  // ---- Мониторы ----
  function renderMonitors() {
    var box = sec('monitors'); if (!box) return; clear(box);
    var m = state.monitors;
    if (!m || !m.monitors || !m.monitors.length) { box.appendChild(card('Мониторы')).appendChild(note('Мониторы не получены.')); return; }
    m.monitors.forEach(function (d) {
      var c = card(d.name + (d.isPrimary ? ' · основной' : ''));
      if (d.brightness != null) c.appendChild(field('Яркость', range(0, 100, 1, Math.round(d.brightness), function (v) { later('b' + d.id, function () { send({ type: 'set_brightness', monitorId: d.id, value: v }); }); })));
      if (d.contrast != null) c.appendChild(field('Контраст', range(0, 100, 1, Math.round(d.contrast), function (v) { later('c' + d.id, function () { send({ type: 'set_contrast', monitorId: d.id, value: v }); }); })));
      c.appendChild(field('Затемнение', range(0, 100, 5, Math.round(d.dim || 0), function (v) { later('d' + d.id, function () { send({ type: 'monitor_dim', monitorId: d.id, value: v }); }); })));
      c.appendChild(button(d.cursorLocked ? 'Снять запирание мыши' : 'Запереть мышь здесь', function () { send({ type: 'monitor_lock', monitorId: d.cursorLocked ? null : d.id }); }));
      if (!d.isPrimary) c.appendChild(button('Сделать основным', function () { send({ type: 'monitor_primary', monitorId: d.id }); }));
      c.appendChild(button('Мышь сюда', function () { send({ type: 'monitor_cursor', monitorId: d.id }); }));
      box.appendChild(c);
    });
    var r = card('Профили дисплеев');
    (m.profiles || []).forEach(function (p) { r.appendChild(button(p.name + (m.activeProfileId === p.id ? ' ✓' : ''), function () { send({ type: 'apply_display_profile', profileId: p.id }); })); });
    r.appendChild(button('Снять все ограничения', function () { send({ type: 'monitor_release' }); }));
    if (m.notice) r.appendChild(note(m.notice.message));
    box.appendChild(r);
  }

  // ---- Погода ----
  function renderWeather() {
    var box = sec('weather'); if (!box) return; clear(box);
    var s = state.settings, w = s && s.weather;
    var c = card('Прогноз погоды');
    if (!w) { c.appendChild(note('Ожидание данных от агента…')); box.appendChild(c); return; }
    var city = textInput(w.city), lat = textInput(w.latitude, 'number'), lon = textInput(w.longitude, 'number'), url = textInput(w.rp5Url, 'url'), mins = textInput(w.refreshMinutes, 'number');
    var provider = selectOf([['auto', 'Автоматически: RP5 для Саратова'], ['rp5', 'RP5'], ['open-meteo', 'Open-Meteo']], w.provider);
    var enabled = check('Загружать прогноз', w.enabled, function (v) { w.enabled = v; });
    c.appendChild(enabled); c.appendChild(field('Город', city)); c.appendChild(field('Широта', lat)); c.appendChild(field('Долгота', lon));
    c.appendChild(field('Источник', provider)); c.appendChild(field('Страница RP5', url)); c.appendChild(field('Обновлять каждые, минут', mins));
    c.appendChild(button('Сохранить и обновить погоду', function () {
      send({ type: 'settings_set', section: 'weather', value: { enabled: w.enabled, city: city.value, latitude: Number(lat.value), longitude: Number(lon.value), provider: provider.value, rp5Url: url.value, refreshMinutes: Number(mins.value) } });
    }));
    c.appendChild(note('Изменения затрагивают погоду на всех подключённых устройствах.'));
    box.appendChild(c);
  }

  // ---- Windows-заставка (в разделе «Часы и заставка») ----
  function renderScreensaver() {
    var box = $('liteWinSaver'); if (!box) return; clear(box);
    var s = state.settings, sv = s && s.screensaver;
    if (!sv) { box.appendChild(note('Ожидание данных от агента…')); return; }
    function push() { send({ type: 'settings_set', section: 'screensaver', value: { allMonitors: sv.allMonitors, showWeather: sv.showWeather, showSystem: sv.showSystem, showAudio: sv.showAudio } }); }
    box.appendChild(check('На всех мониторах', sv.allMonitors, function (v) { sv.allMonitors = v; push(); }));
    box.appendChild(check('Показывать погоду', sv.showWeather, function (v) { sv.showWeather = v; push(); }));
    box.appendChild(check('Показывать показатели ПК', sv.showSystem, function (v) { sv.showSystem = v; push(); }));
    box.appendChild(check('Показывать звук', sv.showAudio, function (v) { sv.showAudio = v; push(); }));
  }

  // ---- Клавиши, OBS ----
  function renderKeys() {
    var box = sec('keys'); if (!box) return; clear(box);
    var snap = ctx.getSnapshot && ctx.getSnapshot(), c = card('Кнопки действий на этой странице');
    var acts = [];
    if (snap) (snap.profiles || []).forEach(function (pr) { if (pr.id === snap.activeProfileId) (pr.pages || []).forEach(function (pg) { if (pg.id === snap.activePageId) acts = pg.actions || []; }); });
    acts = acts.filter(function (a) { return a.actionType; });
    if (!acts.length) c.appendChild(note('Действия не получены.'));
    acts.forEach(function (a) { c.appendChild(button(a.name || ('Слот ' + a.index), function () { send({ type: 'run_action', slotIndex: a.index }); })); });
    box.appendChild(c);
    box.appendChild(note('Горячие клавиши, скрипты и автокликер редактируются в обычной панели на ПК или телефоне: на iOS 9 она не запускается.'));
  }
  function renderObs() {
    var box = sec('obs'); if (!box) return; clear(box);
    var c = card('OBS Studio');
    c.appendChild(button('Подключиться к OBS', function () { send({ type: 'obs_connect' }); }));
    c.appendChild(note('Адрес и пароль OBS задаются в обычной панели.'));
    box.appendChild(c);
  }

  // ---- Профили ----
  function renderProfiles() {
    var box = sec('profiles'); if (!box) return; clear(box);
    var snap = ctx.getSnapshot && ctx.getSnapshot(), c = card('Профили');
    var list = snap && snap.profiles || [];
    list.forEach(function (p) {
      var row = el('div', 'ls-row');
      row.appendChild(button(p.name + (snap.activeProfileId === p.id ? ' ✓' : ''), function () { send({ type: 'set_profile', profileId: p.id }); }));
      c.appendChild(row);
    });
    var name = textInput(''); name.placeholder = 'Название нового профиля';
    c.appendChild(name);
    c.appendChild(button('Создать профиль', function () { if (name.value) { send({ type: 'create_profile', name: name.value, copyFromProfileId: snap && snap.activeProfileId }); name.value = ''; } }));
    box.appendChild(c);
  }

  // ---- Подключение ----
  function renderConnect() {
    var box = sec('connect'); if (!box) return; clear(box);
    var p = state.pair, c = card('Подключение устройств');
    if (p) {
      c.appendChild(el('p', 'ls-pin', p.pin));
      c.appendChild(note('Адреса: ' + (p.addresses || []).join(', ')));
    } else c.appendChild(note('PIN не получен.'));
    c.appendChild(button('Показать новый PIN', function () { state.pair = null; renderConnect(); send({ type: 'get_pair_info' }); }));
    box.appendChild(c);
  }

  // ---- Голосовой помощник: состояние и журнал общения ----
  var KINDS = { heard: 'Услышал', said: 'Ответил', command: 'Команда', error: 'Ошибка', status: 'Статус' };
  function clock(ms) { var d = new Date(ms), p = function (n) { return (n < 10 ? '0' : '') + n; }; return p(d.getHours()) + ':' + p(d.getMinutes()) + ':' + p(d.getSeconds()); }
  function renderAssistant() {
    var box = sec('assistant'); if (!box) return; clear(box);
    var a = state.assistant, online = !!a && a.ageSeconds >= 0 && a.ageSeconds + (new Date().getTime() - state.assistantAt) / 1000 < 45;
    var c = card('Состояние');
    c.appendChild(note(online ? 'Помощник на связи' : a && a.everSeen ? 'Помощник не отвечает' : 'Помощник ещё не выходил на связь'));
    var keys = a ? Object.keys(a.info) : [], k;
    for (k = 0; k < keys.length; k++) { var row = el('div', 'ls-row'); row.appendChild(el('span', 'ls-name', keys[k])); row.appendChild(el('span', '', a.info[keys[k]])); c.appendChild(row); }
    if (!keys.length) c.appendChild(note('Запустите Ирину и подключите её: python pair-deckpanel.py <PIN> 127.0.0.1:4780'));
    box.appendChild(c);
    var log = card('Журнал общения'), entries = a ? a.entries.slice().reverse() : [], i;
    if (!entries.length) log.appendChild(note('Пока пусто: скажите «Фродо, привет».'));
    for (i = 0; i < entries.length && i < 60; i++) {
      var e = entries[i], line = el('div', 'ls-row');
      line.appendChild(el('span', 'ls-name', clock(e.at) + ' ' + (KINDS[e.kind] || e.kind)));
      var text = el('span', '', e.text); if (e.kind === 'error') text.style.color = '#ff8b94'; line.appendChild(text);
      log.appendChild(line);
    }
    box.appendChild(log);
  }

  // ---- Планировщик: задачи, быстрое добавление ----
  var KIND_NAMES = { alarm: 'Будильник', reminder: 'Напоминание', command: 'Команда' };
  var REPEAT_NAMES = { once: 'один раз', daily: 'каждый день', weekdays: 'по будням', weekends: 'по выходным', custom: 'по дням' };
  function renderSchedule() {
    var box = sec('schedule'); if (!box) return; clear(box);
    var sched = ctx.getSchedule && ctx.getSchedule(), tasks = sched ? sched.tasks : [];
    var add = card('Добавить');
    var kind = selectOf([['alarm', 'Будильник'], ['reminder', 'Напоминание']], 'alarm');
    var time = textInput('07:30', 'time');
    var repeat = selectOf([['once', 'Один раз'], ['daily', 'Каждый день'], ['weekdays', 'По будням'], ['weekends', 'По выходным']], 'daily');
    var title = textInput(''); title.placeholder = 'Название (необязательно)';
    add.appendChild(field('Вид', kind)); add.appendChild(field('Время', time)); add.appendChild(field('Повторять', repeat)); add.appendChild(field('Название', title));
    var msg = note('');
    add.appendChild(button('Добавить', function () {
      var d = new Date(), p = function (n) { return (n < 10 ? '0' : '') + n; }, parts = (time.value || '').split(':');
      var date = d.getFullYear() + '-' + p(d.getMonth() + 1) + '-' + p(d.getDate());
      if (repeat.value === 'once' && parts.length === 2 && (Number(parts[0]) * 60 + Number(parts[1])) * 60000 <= (d.getHours() * 60 + d.getMinutes()) * 60000) { d.setDate(d.getDate() + 1); date = d.getFullYear() + '-' + p(d.getMonth() + 1) + '-' + p(d.getDate()); }
      send({ type: 'schedule_set', task: { kind: kind.value, time: time.value, repeat: repeat.value, date: repeat.value === 'once' ? date : null, title: title.value, days: 0, enabled: true } });
      msg.textContent = 'Отправлено';
    }));
    add.appendChild(msg); box.appendChild(add);
    var list = card('Задачи');
    if (!tasks.length) list.appendChild(note('Задач нет. Голосом: «Фродо, поставь будильник на семь тридцать». Подробнее редактируется на ПК: Настройки → Планировщик.'));
    tasks.forEach(function (t) {
      var row = el('div', 'ls-row'), name = el('span', 'ls-name', t.time + ' · ' + t.title + ' (' + (KIND_NAMES[t.kind] || t.kind) + ', ' + (REPEAT_NAMES[t.repeat] || t.repeat) + ')');
      if (!t.enabled) name.style.opacity = '.5';
      row.appendChild(name);
      row.appendChild(button(t.enabled ? 'Выкл.' : 'Вкл.', function () { send({ type: 'schedule_set', task: { id: t.id, title: t.title, kind: t.kind, time: t.time, date: t.date || null, repeat: t.repeat, days: t.days, command: t.command || null, enabled: !t.enabled } }); }));
      row.appendChild(button('Удалить', function () { send({ type: 'schedule_delete', id: t.id }); }));
      list.appendChild(row);
    });
    box.appendChild(list);
  }

  var RENDER = { schedule: renderSchedule, assistant: renderAssistant, general: renderGeneral, audio: renderAudio, mic: renderMic, monitors: renderMonitors, weather: renderWeather, keys: renderKeys, obs: renderObs, profiles: renderProfiles, connect: renderConnect, clock: renderScreensaver };

  function showSection(name) {
    current = name;
    var nodes = document.querySelectorAll('#liteSettings [data-sec]'), i;
    for (i = 0; i < nodes.length; i++) nodes[i].style.display = nodes[i].getAttribute('data-sec') === name ? 'block' : 'none';
    var navs = document.querySelectorAll('#liteSettingsNav button');
    for (i = 0; i < navs.length; i++) navs[i].className = navs[i].getAttribute('data-name') === name ? 'active' : '';
    var title = $('liteSettingsTitle'); if (title) for (i = 0; i < SECTIONS.length; i++) if (SECTIONS[i][0] === name) title.textContent = SECTIONS[i][1];
    if (RENDER[name]) RENDER[name]();
    if (name === 'audio' || name === 'keys' || name === 'profiles') { /* данные берутся из текущего состояния Lite */ }
  }

  function init(c) {
    ctx = c;
    var nav = $('liteSettingsNav'), i;
    for (i = 0; i < SECTIONS.length; i++) (function (def) {
      var b = el('button', '', def[1]); b.type = 'button'; b.setAttribute('data-name', def[0]);
      b.addEventListener('click', function () { showSection(def[0]); }, false); nav.appendChild(b);
    })(SECTIONS[i]);
  }

  function open(section) {
    send({ type: 'settings_get' }); send({ type: 'get_pair_info' }); send({ type: 'update_check' });
    showSection(section || current);
  }

  function onMessage(msg) {
    var t = msg.type, hidden = $('liteSettings').className.indexOf('hide') >= 0;
    if (t === 'settings') state.settings = msg; else if (t === 'mic') state.mic = msg; else if (t === 'monitors') state.monitors = msg;
    else if (t === 'update') state.update = msg; else if (t === 'pair_info') state.pair = msg; else if (t === 'schedule') { state.schedule = msg; } else if (t === 'assistant') { state.assistant = msg; state.assistantAt = new Date().getTime(); } else if (t === 'mixer' || t === 'snapshot') { /* перерисуем ниже */ } else return;
    if (hidden) return;
    // не перерисовываем раздел, пока пользователь двигает ползунок или печатает
    var a = document.activeElement;
    if (a && /INPUT|SELECT/.test(a.tagName) && sec(current) && sec(current).contains(a)) return;
    if (RENDER[current]) RENDER[current]();
    if (current === 'general' || t === 'settings') renderScreensaver();
  }

  global.DPLiteSettings = { init: init, open: open, onMessage: onMessage, show: showSection };
})(window);
