/* Блоки заставки в стиле набора «Steampunk clock design»: погода, показатели ПК и факт часа. ES5, цвета берутся из темы.
 *   var panels = DPPanels.create(element, 'brass');  panels.update({ weather: {...}, metrics: {...}, online: true });
 * Подписи и размеры повторяют компонент Saver набора: крупная температура, строки показателей с тонкими шкалами, «Факт дня» с годом.
 */
(function (global) {
  'use strict';
  var ICONS = {
    sun: 'M12 8a4 4 0 1 0 0 8a4 4 0 1 0 0-8ZM12 2v2M12 20v2M4.9 4.9l1.4 1.4M17.7 17.7l1.4 1.4M2 12h2M20 12h2M4.9 19.1l1.4-1.4M17.7 6.3l1.4-1.4',
    cloud: 'M17.5 19H9a7 7 0 1 1 6.7-9h1.8a4.5 4.5 0 1 1 0 9Z',
    rain: 'M17.5 16H9a7 7 0 1 1 6.7-9h1.8a4.5 4.5 0 1 1 0 9ZM8 19v2M12 19v2M16 19v2',
    snow: 'M12 2v20M4.9 7l14.2 10M4.9 17L19.1 7M9 4l3 2 3-2M9 20l3-2 3 2',
    bolt: 'M13 2L4 14h7l-1 8 9-12h-7z',
    fog: 'M4 8h16M2 12h20M5 16h14M8 20h8'
  };
  var CONDITIONS = {
    CLEAR: ['sun', 'Ясно'], 'MOSTLY CLEAR': ['sun', 'Малооблачно'], CLOUDY: ['cloud', 'Облачно'], OVERCAST: ['cloud', 'Пасмурно'], FOG: ['fog', 'Туман'],
    DRIZZLE: ['rain', 'Морось'], RAIN: ['rain', 'Дождь'], SHOWERS: ['rain', 'Ливень'], SNOW: ['snow', 'Снег'], STORM: ['bolt', 'Гроза']
  };

  function el(tag, css, text) { var e = document.createElement(tag); if (css) e.style.cssText = css; if (text !== undefined) e.textContent = text; return e; }
  function num(v, d) { return typeof v === 'number' && isFinite(v) ? (d ? v.toFixed(d) : String(Math.round(v))) : '—'; }
  function speed(bytes) { if (typeof bytes !== 'number' || !isFinite(bytes)) return '—'; var mb = bytes / 1048576; return mb >= 1 ? mb.toFixed(1) + ' МБ/с' : Math.round(bytes / 1024) + ' КБ/с'; }

  function create(host, theme) {
    var state = { theme: theme, colors: null, refs: {} };
    var root = el('div', 'position:absolute;left:0;top:0;right:0;bottom:0;padding:22px 24px;box-sizing:border-box;display:flex;flex-direction:column;justify-content:space-between;font-family:"Helvetica Neue",Helvetica,Arial,sans-serif;pointer-events:none;overflow:hidden');
    host.appendChild(root);

    function colors() {
      var c = global.DPClocks && global.DPClocks.colors ? global.DPClocks.colors(state.theme) : null;
      return c || { text: '#e8eaee', muted: '#a4a7b1', line: 'rgba(255,255,255,0.18)', accent: '#ffb81a', warn: '#ff5a52' };
    }

    function build() {
      var C = state.colors = colors(), R = state.refs = {}, landscape = host.clientWidth ? host.clientWidth <= host.clientHeight * 1.2 : true;
      root.innerHTML = '';
      root.style.flexDirection = landscape ? 'column' : 'row';
      root.style.gap = landscape ? '0' : '24px';

      // погода
      var weather = el('div', 'display:flex;flex-direction:column;gap:6px;' + (landscape ? '' : 'flex:1.2'));
      var top = el('div', 'display:flex;align-items:center;gap:14px');
      R.icon = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
      R.icon.setAttribute('viewBox', '0 0 24 24'); R.icon.setAttribute('width', '54'); R.icon.setAttribute('height', '54'); R.icon.setAttribute('fill', 'none');
      R.icon.setAttribute('stroke', C.muted); R.icon.setAttribute('stroke-width', '1.5'); R.icon.setAttribute('stroke-linecap', 'round'); R.icon.setAttribute('stroke-linejoin', 'round');
      R.iconPath = document.createElementNS('http://www.w3.org/2000/svg', 'path'); R.icon.appendChild(R.iconPath);
      R.temp = el('div', 'font-size:58px;font-weight:500;line-height:1;color:' + C.text, '—');
      top.appendChild(R.icon); top.appendChild(R.temp);
      R.desc = el('div', 'font-size:20px;color:' + C.text, 'Погода недоступна');
      R.city = el('div', 'font-size:12px;line-height:1.6;letter-spacing:0.12em;text-transform:uppercase;color:' + C.muted, '');
      weather.appendChild(top); weather.appendChild(R.desc); weather.appendChild(R.city);
      root.appendChild(weather);

      // показатели ПК
      var sys = el('div', 'display:flex;flex-direction:column;gap:9px;' + (landscape ? 'margin-top:14px' : 'flex:1'));
      var net = el('div', 'display:flex;align-items:center;gap:10px');
      R.sig = document.createElementNS('http://www.w3.org/2000/svg', 'svg'); R.sig.setAttribute('viewBox', '0 0 24 24'); R.sig.setAttribute('width', '24'); R.sig.setAttribute('height', '24'); R.sig.setAttribute('fill', C.muted);
      R.bars = [];
      for (var i = 0; i < 4; i++) { var r = document.createElementNS('http://www.w3.org/2000/svg', 'rect'); r.setAttribute('x', 2 + i * 5.5); r.setAttribute('y', 20 - (i + 1) * 4.5); r.setAttribute('width', 3.4); r.setAttribute('height', (i + 1) * 4.5); R.sig.appendChild(r); R.bars.push(r); }
      var netText = el('div', 'display:flex;flex-direction:column;gap:2px;min-width:0');
      R.netTitle = el('span', 'font-size:14px;color:' + C.text, 'Интернет');
      R.netSpeed = el('span', 'font-size:12px;letter-spacing:0.06em;text-transform:uppercase;color:' + C.muted, '—');
      netText.appendChild(R.netTitle); netText.appendChild(R.netSpeed); net.appendChild(R.sig); net.appendChild(netText); sys.appendChild(net);
      R.rows = {};
      [['cpu', 'CPU'], ['gpu', 'GPU'], ['ram', 'RAM'], ['disk', 'Диск C']].forEach(function (def) {
        var row = el('div', 'display:flex;flex-direction:column;gap:3px');
        var head = el('div', 'display:flex;justify-content:space-between;font-size:12px;letter-spacing:0.1em;text-transform:uppercase;color:' + C.muted);
        var name = el('span', '', def[1]), val = el('span', 'white-space:nowrap;color:' + C.text, '—');
        head.appendChild(name); head.appendChild(val);
        var track = el('div', 'height:5px;border:1px solid ' + C.line + ';box-sizing:border-box;overflow:hidden');
        var fill = el('div', 'height:100%;width:0%;background:' + C.accent);
        track.appendChild(fill); row.appendChild(head); row.appendChild(track); sys.appendChild(row);
        R.rows[def[0]] = { val: val, fill: fill };
      });
      root.appendChild(sys);

      // факт
      var fact = el('div', 'display:flex;flex-direction:column;gap:6px;border-left:1px solid ' + C.line + ';padding-left:14px;' + (landscape ? 'margin-top:14px' : 'flex:1.3'));
      var head2 = el('div', 'display:flex;justify-content:space-between;font-size:11px;letter-spacing:0.16em;text-transform:uppercase;color:' + C.muted);
      head2.appendChild(el('span', '', 'Факт часа')); R.factLabel = el('span', '', ''); head2.appendChild(R.factLabel);
      R.factYear = el('div', 'font-size:34px;font-weight:500;line-height:1;color:' + C.text, '');
      R.factText = el('div', 'font-size:14px;line-height:1.4;color:' + C.text, '');
      fact.appendChild(head2); fact.appendChild(R.factYear); fact.appendChild(R.factText);
      root.appendChild(fact);
      state.factHour = -1;
    }

    function update(data) {
      if (!state.refs.temp) return;
      var C = state.colors, R = state.refs, w = data.weather, m = data.metrics || {};
      if (w && typeof w.temperature === 'number') {
        var t = Math.round(w.temperature), cond = CONDITIONS[w.condition] || ['cloud', w.condition || ''];
        R.temp.textContent = (t > 0 ? '+' : t < 0 ? '−' : '') + Math.abs(t) + '°';
        R.iconPath.setAttribute('d', ICONS[cond[0]]);
        R.desc.textContent = cond[1];
        var extra = [];
        if (typeof w.feelsLike === 'number') extra.push('ощущается ' + (w.feelsLike > 0 ? '+' : w.feelsLike < 0 ? '−' : '') + Math.abs(Math.round(w.feelsLike)) + '°');
        if (typeof w.windSpeed === 'number') extra.push('ветер ' + w.windSpeed.toFixed(1) + ' м/с');
        if (typeof w.humidity === 'number') extra.push('влажность ' + Math.round(w.humidity) + '%');
        if (typeof w.pressureMmHg === 'number') extra.push(Math.round(w.pressureMmHg) + ' мм рт. ст.');
        R.city.innerHTML = '';
        R.city.appendChild(document.createTextNode(w.city || ''));
        R.city.appendChild(document.createElement('br'));
        R.city.appendChild(document.createTextNode(extra.slice(0, 2).join(' · ')));
        if (extra.length > 2) { R.city.appendChild(document.createElement('br')); R.city.appendChild(document.createTextNode(extra.slice(2).join(' · '))); }
      } else {
        R.temp.textContent = '—'; R.desc.textContent = 'Погода недоступна'; R.city.textContent = 'Ожидание данных от ПК';
      }
      // сеть
      var down = m['net.down'], up = m['net.up'];
      R.netTitle.textContent = data.online === false ? 'Нет связи с ПК' : 'Интернет';
      R.netSpeed.textContent = '↓ ' + speed(down) + '  ↑ ' + speed(up);
      var level = data.online === false ? 0 : typeof down === 'number' ? (down > 2e6 ? 4 : down > 4e5 ? 3 : down > 3e4 ? 2 : 1) : 1;
      for (var i = 0; i < 4; i++) R.bars[i].setAttribute('opacity', i < level ? 1 : 0.25);
      // строки показателей
      function row(key, value, text, hot) {
        var r = R.rows[key], pct = typeof value === 'number' && isFinite(value) ? Math.max(0, Math.min(100, value)) : 0;
        r.val.textContent = text; r.fill.style.width = pct + '%'; r.fill.style.background = hot ? C.warn : C.accent;
      }
      var cpuT = typeof m['cpu.temp'] === 'number' ? ' · ' + Math.round(m['cpu.temp']) + '°' : '';
      var gpuT = typeof m['gpu.temp'] === 'number' ? ' · ' + Math.round(m['gpu.temp']) + '°' : '';
      row('cpu', m['cpu.load'], num(m['cpu.load']) + '%' + cpuT, m['cpu.load'] > 90 || m['cpu.temp'] > 85);
      row('gpu', m['gpu.load'], num(m['gpu.load']) + '%' + gpuT, m['gpu.load'] > 95 || m['gpu.temp'] > 85);
      row('ram', m['ram.load'], num(m['ram.used'], 1) + ' ГБ · ' + num(m['ram.load']) + '%', m['ram.load'] > 90);
      row('disk', m['disk.used.C'], num(m['disk.used.C']) + '%', m['disk.used.C'] > 92);
      // факт часа
      var now = data.now || new Date();
      if (state.factHour !== now.getHours() && global.DPFacts) {
        state.factHour = now.getHours();
        var f = global.DPFacts.at(now);
        R.factYear.textContent = f.year; R.factLabel.textContent = f.label; R.factText.textContent = f.text;
      }
    }

    build();
    return {
      update: update,
      setTheme: function (t) { if (t !== state.theme) { state.theme = t; build(); } },
      rebuild: build,
      destroy: function () { if (root.parentNode) root.parentNode.removeChild(root); }
    };
  }

  global.DPPanels = { create: create };
})(window);
