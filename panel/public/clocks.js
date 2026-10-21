/* DeckPanel: часы из набора «Steampunk clock design»: скелетон (латунь, ночь, графит, Хэллоуин, чертёж) и G-Shock (радуга, фиолет, красный, сталь).
 * Один общий модуль для всех экранов: основная панель, заставка, Lite (iPad). Чистый ES5 без зависимостей: работает на iOS 9.
 * Геометрия, шестерни, зацепление и формулы стрелок перенесены из компонента Watch набора.
 *
 *   var clock = DPClocks.create(element, { theme: 'brass', numerals: 'roman' });   // numerals: 'roman' | 'arabic'
 *   clock.setTheme('night'); clock.destroy();
 * Часы тикают сами (раз в 40 мс, пока вкладка видна). Тема берётся из тех же идентификаторов, что и тема панели.
 */
(function (global) {
  'use strict';
  var NS = 'http://www.w3.org/2000/svg';

  function f(n) { return n.toFixed(1); }
  function rnd(i, k) { var x = Math.sin(i * 127.1 + k * 311.7) * 43758.5453; return x - Math.floor(x); }
  function pol(r, a) { return [r * Math.cos(a), r * Math.sin(a)]; }
  function p2(n) { return (n < 10 ? '0' : '') + n; }

  // ---- палитры тем: ramp[0..8] это accent-100..900 из набора ----
  var RAMPS = {
    brass: { bg: '#14100c', acc2: '#b8704c', ramp: ['#2a1d12', '#42301b', '#5e4423', '#7f5c2e', '#a07838', '#bb9355', '#d0ae7a', '#e2caa0', '#f0e2c4'] },
    night: { bg: '#0f1216', acc2: '#7f9bb5', ramp: ['#1b2631', '#293a4b', '#3b5167', '#506a84', '#6a869f', '#8aa3ba', '#a8bccd', '#c6d3de', '#e2e9ef'] },
    mono: { bg: '#121212', acc2: '#8a8a8a', ramp: ['#1c1c1c', '#303030', '#484848', '#666666', '#858585', '#a3a3a3', '#bdbdbd', '#d4d4d4', '#ebebeb'] },
    blueprint: { bg: '#f2f2f3', acc2: '#5980a6', ramp: ['#dfe7ef', '#c9d8e6', '#adc3d8', '#8ba8c4', '#5980a6', '#4f739a', '#46698c', '#3a5877', '#2b4259'] },
    halloween: { bg: '#0d1517', acc2: '#f1d54a', ramp: ['#2e1a0a', '#4b2a10', '#6e3f15', '#94571b', '#bd7122', '#e08a2c', '#f2a850', '#f8c786', '#fde6c4'],
      wf: '#1b3338', wl: '#e08a2a', wh: '#f1ead8', whf: '#f1ead8', wt: '#ff9a2e', wa: '#ff9a2e', moon: true, gearOpacity: 0.12, glow: '#ff7a1a' }
  };
  var GS = {
    'gs-rainbow': { acc: '#ffb81a', gb: 'rgba(235,238,240,0.22)', gb2: 'rgba(255,255,255,0.08)', gbs: '#c9ced3', gd: '#08080a', gl: '#d9dfd8', gh: '#eef1f2', ghs: '#0a0a0a', rain: true },
    'gs-violet': { acc: '#a66bf0', gb: '#2a2b2e', gb2: '#18191b', gbs: '#5b5d63', gd: '#101113', gl: '#cdb8ff', gh: '#eef1f2', ghs: '#0a0a0a' },
    'gs-red': { acc: '#e03a3a', gb: '#2a2b2e', gb2: '#18191b', gbs: '#5b5d63', gd: '#101113', gl: '#ff7a7a', gh: '#eef1f2', ghs: '#0a0a0a' },
    'gs-green': { acc: '#cfd3d6', gb: '#aeb4b9', gb2: '#1a1c1b', gbs: '#e1e4e6', gd: '#3f6e55', gl: '#d9dfd8', gh: '#0c0d0d', ghs: '#d3d7da' }
  };
  var RAINBOW = ['#ff4d4d', '#ff7a1a', '#ffb81a', '#e6e61a', '#8ce61a', '#2ee65a', '#1ae6b8', '#1ab8e6', '#1a6ee6', '#6a4de6', '#a64de6', '#e64da6'];

  // афиши старых фильмов (общественное достояние): список подгружается один раз, на циферблате Хэллоуин меняются каждый час
  var posters = { list: null, loading: false, waiters: [] };
  function loadPosters(done) {
    if (posters.list) { done(); return; }
    posters.waiters.push(done);
    if (posters.loading) return;
    posters.loading = true;
    try {
      var x = new XMLHttpRequest();
      x.open('GET', '/halloween/manifest.json?v=2', true);
      x.onreadystatechange = function () {
        if (x.readyState !== 4) return;
        try { posters.list = x.status === 200 ? JSON.parse(x.responseText) : []; } catch (e) { posters.list = []; }
        var w = posters.waiters.splice(0); for (var i = 0; i < w.length; i++) w[i]();
      };
      x.send();
    } catch (e) { posters.list = []; }
  }
  function posterFor(date) {
    if (!posters.list || !posters.list.length) return null;
    var start = new Date(date.getFullYear(), 0, 0), day = Math.floor((date - start) / 86400000);
    return posters.list[(day * 24 + date.getHours()) % posters.list.length];
  }

  function palette(theme) {
    var base = RAMPS[theme] || RAMPS.brass, r = base.ramp;
    var dark = theme !== 'blueprint';
    return {
      bg: base.bg, a6: r[5], a7: r[6], a8: r[7], a9: r[8], acc2: base.acc2, dark: dark,
      wl: base.wl || r[6], wf: base.wf || base.bg, wa: base.wa || base.acc2, wh: base.wh || r[8], whf: base.whf || base.wf || base.bg,
      wt: base.wt || r[7], moon: !!base.moon, gearOpacity: base.gearOpacity == null ? 1 : base.gearOpacity, glow: base.glow || ''
    };
  }

  // ---- построение SVG ----
  function el(name, attrs, parent) {
    var e = document.createElementNS(NS, name);
    if (attrs) for (var k in attrs) if (attrs.hasOwnProperty(k)) e.setAttribute(k, attrs[k]);
    if (parent) parent.appendChild(e);
    return e;
  }
  function ring(cx, cy, r) { return 'M' + f(cx + r) + ' ' + f(cy) + 'A' + f(r) + ' ' + f(r) + ' 0 1 0 ' + f(cx - r) + ' ' + f(cy) + 'A' + f(r) + ' ' + f(r) + ' 0 1 0 ' + f(cx + r) + ' ' + f(cy) + 'Z'; }
  function rad(r1, r2, n, a0) { var d = '', a; for (var k = 0; k < n; k++) { a = (a0 || 0) + k * 2 * Math.PI / n; d += 'M' + f(r1 * Math.cos(a)) + ' ' + f(r1 * Math.sin(a)) + 'L' + f(r2 * Math.cos(a)) + ' ' + f(r2 * Math.sin(a)); } return d; }
  function ticks(r1, r2, n, step) { var d = '', a; for (var k = 0; k < n; k++) { if (step && k % step === 0) continue; a = k * 2 * Math.PI / n; d += 'M' + f(r1 * Math.cos(a)) + ' ' + f(r1 * Math.sin(a)) + 'L' + f(r2 * Math.cos(a)) + ' ' + f(r2 * Math.sin(a)); } return d; }

  function buildGears() {
    var defs = [{ T: 34, x: -75, y: -55 }, { p: 0, a: 20, T: 18 }, { p: 1, a: -30, T: 24 }, { p: 0, a: 130, T: 16 }, { p: 1, a: 100, T: 20 }, { p: 4, a: 20, T: 14 }, { p: 2, a: 60, T: 16 }];
    function circ(r) { return 'M' + f(r) + ' 0A' + f(r) + ' ' + f(r) + ' 0 1 0 ' + f(-r) + ' 0A' + f(r) + ' ' + f(r) + ' 0 1 0 ' + f(r) + ' 0Z'; }
    defs.forEach(function (g) {
      g.r = g.T * 2;
      if (g.p !== undefined) { var p = defs[g.p], a = g.a * Math.PI / 180, d = p.r + g.r; g.x = p.x + d * Math.cos(a); g.y = p.y + d * Math.sin(a); g.ar = a; }
      var ro = g.r + 3, rr = g.r - 4, P = 2 * Math.PI / g.T, o = '', k, c, pts, j;
      for (k = 0; k < g.T; k++) {
        c = k * P;
        pts = [[rr, c - 0.45 * P], [ro, c - 0.2 * P], [ro, c + 0.2 * P], [rr, c + 0.45 * P]];
        for (j = 0; j < 4; j++) { var q = pol(pts[j][0], pts[j][1]); o += (k === 0 && j === 0 ? 'M' : 'L') + f(q[0]) + ' ' + f(q[1]); }
      }
      g.outline = o + 'Z';
      var ri = rr - 5, rh = Math.max(6, g.r * 0.18), w = g.r * 0.06 + 1.5;
      g.rings = circ(ri) + circ(rh);
      var n = g.T >= 30 ? 6 : g.T >= 18 ? 5 : 4, s = '';
      for (k = 0; k < n; k++) {
        var ph = k * 2 * Math.PI / n + 0.3, cs = Math.cos(ph), sn = Math.sin(ph), arr = [[rh, -w], [ri, -w], [ri, w], [rh, w]], out = [];
        for (j = 0; j < 4; j++) out.push(f(arr[j][0] * cs - arr[j][1] * sn) + ' ' + f(arr[j][0] * sn + arr[j][1] * cs));
        s += 'M' + out.join('L') + 'Z';
      }
      g.spokes = s;
      g.dot = f(Math.max(3, rh * 0.5));
    });
    return defs;
  }
  var GEARS = buildGears();
  function spiral() { var sp = '', k, a, r, q; for (k = 0; k <= 90; k++) { a = k * 0.25; r = 4 + k * 0.38; q = pol(r, a); sp += (k ? 'L' : 'M') + f(q[0]) + ' ' + f(q[1]); } return sp; }

  // ---- скелетон ----
  function buildSteam(svg, theme, numerals, P) {
    svg.setAttribute('viewBox', '-310 -310 620 620');
    svg.setAttribute('fill', 'none');
    svg.setAttribute('stroke-linejoin', 'round');
    svg.setAttribute('stroke-linecap', 'round');
    var S = { stroke: P.wl, 'stroke-width': 1.5 };
    var g = el('g', S, svg), k, q, d;
    el('rect', { x: 288, y: -20, width: 22, height: 40, fill: P.wf }, g);
    el('path', { d: 'M296 -14 V14 M302 -14 V14', 'stroke-width': 1 }, g);
    el('circle', { r: 292, fill: P.wf, 'fill-opacity': 0.3 }, g);
    el('circle', { r: 272 }, g);
    var riv = el('g', { fill: P.wa, 'stroke-width': 1 }, g);
    for (k = 0; k < 24; k++) { q = pol(281, k * Math.PI / 12); el('circle', { cx: f(q[0]), cy: f(q[1]), r: 3.5 }, riv); }

    var posterLayer = null;
    if (P.moon) {
      buildMoonScene(g, P);
      var pclip = el('clipPath', { id: 'dppclip' }, el('defs', null, g)); el('circle', { r: 238 }, pclip);
      var pg = el('g', { 'clip-path': 'url(#dppclip)' }, g);
      var pimg = el('image', { x: -238, y: -238, width: 476, height: 476, preserveAspectRatio: 'xMidYMid slice', opacity: 0 }, pg);
      posterLayer = { img: pimg, hour: -1 };
      loadPosters(function () { posterLayer.hour = -1; });
    }

    el('circle', { r: 258 }, g);
    el('circle', { r: 236, 'stroke-width': 1 }, g);

    // украшения циферблата по теме
    var A6 = P.a6, A7 = P.a7, texts = [];
    function deco(dd, s, w, op, fl) { el('path', { d: dd, stroke: s, 'stroke-width': w, opacity: op, fill: fl || 'none' }, g); }
    function tx(t, x, y, z, c, ls) { texts.push({ t: t, x: x, y: y - z * 0.35, z: z, c: c, ls: ls || 1 }); }
    if (theme === 'brass') {
      deco(rad(240, 256, 180), A6, 0.7, 0.55); deco(ring(0, 0, 262), A6, 1, 0.6); deco(ring(0, 0, 266), A6, 0.6, 0.5); deco(ring(0, 0, 232), A6, 0.8, 0.6);
      tx('21 JEWELS', 78, 150, 12, A7, 4); tx('AUTOMATIC', 78, 168, 10, A7, 4);
    } else if (theme === 'night') {
      for (k = 0; k < 110; k++) { var rr = 24 + rnd(k, 1) * 200, aa = rnd(k, 2) * 6.283; deco(ring(rr * Math.cos(aa), rr * Math.sin(aa), 0.8 + rnd(k, 3) * 1.4), 'none', 0, 0.25 + rnd(k, 4) * 0.65, P.a8); }
      var ph = ((((Date.now() / 86400000) - 10962.1) / 29.530588 % 1) + 1) % 1, dx = (ph < 0.5 ? 1 : -1) * 60 * (1 - Math.cos(ph * 2 * Math.PI)) / 2;
      deco(ring(0, 152, 44), A7, 1.5, 0.9, P.wf); deco(ring(0, 152, 30), 'none', 0, 1, A7); deco(ring(dx, 152, 30), 'none', 0, 1, P.wf); deco(ring(0, 152, 44), A7, 1.5, 0.9);
      tx('LUNA', 0, 214, 11, A7, 6);
    } else if (theme === 'mono') {
      deco('M148 -17 H206 V17 H148 Z', A7, 1.5, 1, P.wf); deco(ring(0, 0, 232), A7, 1, 0.5);
      tx(String(new Date().getDate()), 178, 7, 24, P.a9, 1); tx('AUTOMATIC', 0, -140, 12, A7, 7); tx('SWISS MADE', 0, 160, 10, A7, 6);
    } else if (theme === 'blueprint') {
      deco(ring(0, 0, 300), A6, 1, 0.8); deco(rad(296, 306, 24), A6, 1, 0.9); deco('M-306 0H306M0 -306V306', A6, 0.8, 0.5); deco('M-240 -296H240M-240 -302V-290M240 -302V-290', A6, 1, 0.9); deco(ring(0, 0, 160), A6, 0.8, 0.45);
      tx('Ø 44.0', 0, -280, 14, A7, 3); tx('SECTION A–A', -200, 292, 11, A7, 3); tx('1:1', 220, 292, 11, A7, 3);
    }
    for (k = 0; k < texts.length; k++) {
      var t = texts[k], te = el('text', { x: f(t.x), y: f(t.y + t.z * 0.35), 'text-anchor': 'middle', fill: t.c, stroke: 'none', 'font-size': t.z, 'letter-spacing': t.ls, 'font-family': P.font, 'font-weight': 500 }, svg);
      te.textContent = t.t;
    }

    // риски
    var mi = '', ma = '', a, c, s;
    for (k = 0; k < 60; k++) {
      a = (k * 6 - 90) * Math.PI / 180; c = Math.cos(a); s = Math.sin(a);
      if (k % 5) mi += 'M' + f(254 * c) + ' ' + f(254 * s) + 'L' + f(246 * c) + ' ' + f(246 * s);
      else ma += 'M' + f(254 * c) + ' ' + f(254 * s) + 'L' + f(240 * c) + ' ' + f(240 * s);
    }
    el('path', { d: mi, stroke: P.wl, 'stroke-width': 1 }, svg);
    el('path', { d: ma, stroke: P.wl, 'stroke-width': 2.2 }, svg);

    // цифры
    var labels = numerals === 'arabic' ? ['12', '1', '2', '3', '4', '5', '6', '7', '8', '9', '10', '11'] : ['XII', 'I', 'II', 'III', 'IIII', 'V', 'VI', 'VII', 'VIII', 'IX', 'X', 'XI'];
    for (k = 0; k < 12; k++) {
      if (theme === 'mono' && k % 3) continue;
      q = pol(217, (k * 30 - 90) * Math.PI / 180);
      var ne = el('text', { x: f(q[0]), y: f(q[1]), 'text-anchor': 'middle', 'dominant-baseline': 'central', fill: P.wt, stroke: 'none', 'font-size': 32, 'font-weight': 500, 'font-family': P.font }, svg);
      ne.setAttribute('dy', '0.35em');
      ne.removeAttribute('dominant-baseline');
      ne.textContent = labels[k];
      if (P.glow) ne.style.filter = 'drop-shadow(0 0 5px ' + P.glow + ')';
    }

    // механизм: шестерни и балансир
    var mech = el('g', { opacity: P.gearOpacity, stroke: P.wl }, svg), gearEls = [];
    GEARS.forEach(function (gr) {
      var gg = el('g', null, mech);
      el('path', { d: gr.outline }, gg);
      el('path', { d: gr.rings, 'stroke-width': 1.2 }, gg);
      el('path', { d: gr.spokes, fill: P.wf, 'stroke-width': 1.2 }, gg);
      el('circle', { r: gr.dot, fill: P.wa, 'stroke-width': 1 }, gg);
      gearEls.push(gg);
    });
    var bal = el('g', { transform: 'translate(-70 95)' }, mech);
    el('circle', { r: 46, 'stroke-width': 1 }, bal);
    var balance = el('g', null, bal);
    el('circle', { r: 40, 'stroke-width': 3 }, balance);
    el('path', { d: 'M-40 0 H40 M0 -40 V40 M-28 -28 L28 28 M28 -28 L-28 28', 'stroke-width': 1 }, balance);
    el('path', { d: spiral(), 'stroke-width': 1 }, balance);
    el('circle', { cx: 40, cy: 0, r: 4, fill: P.wa }, balance); el('circle', { cx: -40, cy: 0, r: 4, fill: P.wa }, balance);
    el('circle', { r: 5, fill: P.wa }, bal);

    // стрелки: формы зависят от темы
    var h;
    if (theme === 'brass') h = { hourD: 'M0 26 L-4 4 L-4 -58 C-15 -70 -13 -92 0 -112 C13 -92 15 -70 4 -58 L4 4 Z', hourD2: ring(0, -84, 5.5), minuteD: 'M0 30 L-3.5 6 L-3.5 -150 C-10 -160 -9 -178 0 -202 C9 -178 10 -160 3.5 -150 L3.5 6 Z', minuteD2: ring(0, -168, 6) };
    else if (theme === 'night') h = { hourD: 'M0 24 L-8 6 L-6 -100 L0 -124 L6 -100 L8 6 Z', hourD2: 'M0 -18 V-98', minuteD: 'M0 30 L-7 8 L-5 -182 L0 -208 L5 -182 L7 8 Z', minuteD2: 'M0 -18 V-180' };
    else if (theme === 'mono') h = { hourD: 'M-6 24 H6 V-112 H-6 Z', hourD2: '', minuteD: 'M-5 30 H5 V-204 H-5 Z', minuteD2: '' };
    else if (theme === 'blueprint') h = { hourD: 'M0 22 L-3 22 L-2.5 -118 L0 -130 L2.5 -118 L3 22 Z', hourD2: ring(0, 40, 5), minuteD: 'M0 28 L-2.5 28 L-2 -196 L0 -210 L2 -196 L2.5 28 Z', minuteD2: ring(0, 44, 5) };
    else h = { hourD: 'M0 24 L-7 8 L-8 -22 L0 -128 L8 -22 L7 8 Z', hourD2: ring(0, -72, 9), minuteD: 'M0 30 L-5.5 10 L-6 -40 L0 -200 L6 -40 L5.5 10 Z', minuteD2: 'M0 -60 V-150' };
    var hourG = el('g', { fill: P.whf, stroke: P.wh, 'stroke-width': 1.8 }, svg);
    el('path', { d: h.hourD }, hourG); if (h.hourD2) el('path', { d: h.hourD2 }, hourG);
    var minG = el('g', { fill: P.whf, stroke: P.wh, 'stroke-width': 1.8 }, svg);
    el('path', { d: h.minuteD }, minG); if (h.minuteD2) el('path', { d: h.minuteD2, 'stroke-width': 1 }, minG);
    var secG = el('g', { stroke: P.wa, 'stroke-width': 1.4 }, svg);
    el('path', { d: 'M0 22 V-226' }, secG); el('circle', { cy: 34, r: 8, fill: P.wf }, secG); el('circle', { cy: -190, r: 5, fill: P.wf }, secG);
    el('circle', { r: 10, fill: P.whf, stroke: P.wh, 'stroke-width': 1.8 }, svg);
    el('circle', { r: 3.5, fill: P.wh, stroke: 'none' }, svg);

    return {
      tick: function (t, H, M, S) {
        var base = t / 1000 * 6, rot = [], i, gr, a, ap;
        for (i = 0; i < GEARS.length; i++) {
          gr = GEARS[i];
          if (gr.p === undefined) rot[i] = base;
          else { a = gr.ar; ap = a * 180 / Math.PI; rot[i] = ap + 180 + 180 / gr.T - (GEARS[gr.p].T / gr.T) * (rot[gr.p] - ap); }
          gearEls[i].setAttribute('transform', 'translate(' + f(gr.x) + ' ' + f(gr.y) + ') rotate(' + f(rot[i]) + ')');
        }
        var m = M + S / 60, hh = (H % 12) + m / 60;
        balance.setAttribute('transform', 'rotate(' + f(Math.sin(t / 1000 * 2 * Math.PI * 1.25) * 100) + ')');
        hourG.setAttribute('transform', 'rotate(' + f(hh * 30) + ')');
        minG.setAttribute('transform', 'rotate(' + f(m * 6) + ')');
        secG.setAttribute('transform', 'rotate(' + f(S * 6) + ')');
        if (posterLayer) {
          var now = new Date(), key = now.getDate() * 100 + now.getHours();
          if (posterLayer.hour !== key && posters.list) {
            posterLayer.hour = key;
            var pst = posterFor(now);
            if (pst) {
              posterLayer.img.setAttributeNS('http://www.w3.org/1999/xlink', 'xlink:href', '/halloween/' + pst.file);
              posterLayer.img.setAttribute('opacity', 1);          // только афиша, без подписей
            }
          }
        }
      }
    };
  }

  // Хэллоуин: лунный пейзаж за стрелками (из набора)
  function buildMoonScene(parent, P) {
    var defs = el('defs', null, parent);
    var cp = el('clipPath', { id: 'dpmclip' }, defs); el('circle', { r: 240 }, cp);
    var rg = el('radialGradient', { id: 'dpmoon' }, defs);
    el('stop', { offset: 0, 'stop-color': '#f6d96a', 'stop-opacity': 0.9 }, rg); el('stop', { offset: 0.55, 'stop-color': '#f6d96a', 'stop-opacity': 0.28 }, rg); el('stop', { offset: 1, 'stop-color': '#f6d96a', 'stop-opacity': 0 }, rg);
    el('circle', { cx: 72, cy: -92, r: 105, fill: 'url(#dpmoon)', stroke: 'none' }, parent);
    var g = el('g', { 'clip-path': 'url(#dpmclip)', stroke: 'none' }, parent);
    el('circle', { cx: 72, cy: -92, r: 40, fill: '#f6dc72' }, g);
    el('path', { d: 'M-236 128 Q-150 96 -60 128 T110 124 T236 112 V236 H-236Z', fill: '#081012' }, g);
    el('path', { d: 'M-118 128 V54 L-92 34 L-66 54 L-38 42 V128Z M-100 54 V6 L-90 -18 L-80 6 V54Z M-56 128 V66 L-46 46 L-36 66 V128Z', fill: '#081012' }, g);
    var win = el('g', { fill: '#f6c84a' }, g), wins = [[-104, 68], [-88, 68], [-93, -2], [-104, 92], [-72, 92], [-49, 78]], i;
    for (i = 0; i < wins.length; i++) el('rect', { x: wins[i][0], y: wins[i][1], width: 7, height: 10 }, win);
    el('path', { d: 'M158 128 V36 M158 84 L136 58 M158 66 L180 40 M158 100 L186 78 M136 58 L128 44 M180 40 L186 26', stroke: '#081012', 'stroke-width': 4, 'stroke-linecap': 'round', fill: 'none' }, g);
    el('g', { fill: '#081012' }, g).innerHTML = '';
    var bats = el('g', { fill: '#081012' }, g);
    el('path', { d: 'M52 -126 c-5-7-14-7-19-1 c4-2 8 0 10 4 c3-2 5 0 9 3 c4-3 6-5 9-3 c2-4 6-6 10-4 c-5-6-14-6-19 1Z' }, bats);
    el('path', { d: 'M118 -150 c-4-6-12-6-16-1 c3-2 7 0 8 3 c3-2 4 0 8 2 c3-2 5-4 8-2 c1-3 5-5 8-3 c-4-5-12-5-16 1Z' }, bats);
    el('path', { d: 'M104 -64 c-3-5-10-5-13-1 c2-2 6 0 7 2 c2-1 3 0 6 2 c2-2 4-3 6-2 c1-2 4-4 7-2 c-3-4-10-4-13 1Z' }, bats);
    el('ellipse', { cx: 124, cy: 116, rx: 17, ry: 13, fill: '#e8731f' }, g); el('ellipse', { cx: -150, cy: 122, rx: 13, ry: 10, fill: '#e8731f' }, g);
  }

  // ---- G-Shock ----
  function lcdSegs(H, M, S, on, off) {
    var out = [], map = ['abcdef', 'bc', 'abdeg', 'abcdg', 'bcfg', 'acdfg', 'acdefg', 'abc', 'abcdefg', 'abcdfg'];
    function hz(x1, x2, y, t) { var pts = [[x1, y], [x1 + t / 2, y - t / 2], [x2 - t / 2, y - t / 2], [x2, y], [x2 - t / 2, y + t / 2], [x1 + t / 2, y + t / 2]], s = [], i; for (i = 0; i < pts.length; i++) s.push(f(pts[i][0]) + ' ' + f(pts[i][1])); return 'M' + s.join('L') + 'Z'; }
    function vt(x, y1, y2, t) { var pts = [[x, y1], [x + t / 2, y1 + t / 2], [x + t / 2, y2 - t / 2], [x, y2], [x - t / 2, y2 - t / 2], [x - t / 2, y1 + t / 2]], s = [], i; for (i = 0; i < pts.length; i++) s.push(f(pts[i][0]) + ' ' + f(pts[i][1])); return 'M' + s.join('L') + 'Z'; }
    function digit(n, x0, y0, w, h, t) {
      var m = map[n], hh = h / 2, g = t * 0.55, segs = { a: hz(x0 + g, x0 + w - g, y0 + t / 2, t), g: hz(x0 + g, x0 + w - g, y0 + hh, t), d: hz(x0 + g, x0 + w - g, y0 + h - t / 2, t), f: vt(x0 + t / 2, y0 + g, y0 + hh - g * 0.5, t), b: vt(x0 + w - t / 2, y0 + g, y0 + hh - g * 0.5, t), e: vt(x0 + t / 2, y0 + hh + g * 0.5, y0 + h - g, t), c: vt(x0 + w - t / 2, y0 + hh + g * 0.5, y0 + h - g, t) }, ks = 'abcdefg', i;
      for (i = 0; i < 7; i++) out.push({ d: segs[ks[i]], f: m.indexOf(ks[i]) >= 0 ? on : off });
    }
    var hs = p2(H), ms = p2(M), ss = p2(S);
    digit(+hs[0], -64, -18, 17, 34, 3.6); digit(+hs[1], -43, -18, 17, 34, 3.6);
    digit(+ms[0], -9, -18, 17, 34, 3.6); digit(+ms[1], 12, -18, 17, 34, 3.6);
    digit(+ss[0], 40, 2, 9, 14, 2); digit(+ss[1], 52, 2, 9, 14, 2);
    function dot(x, y) { return 'M' + f(x - 2) + ' ' + f(y - 2) + 'h4v4h-4Z'; }
    var blink = S % 2 === 0 ? on : 'rgba(217,223,216,0.25)';
    out.push({ d: dot(-25, -8), f: blink }, { d: dot(-25, 6), f: blink });
    return out;
  }
  function oct(R) { var d = '', k, a; for (k = 0; k < 8; k++) { a = (22.5 + 45 * k) * Math.PI / 180; d += (k ? 'L' : 'M') + f(R * Math.cos(a)) + ' ' + f(R * Math.sin(a)); } return d + 'Z'; }

  function buildGShock(svg, theme, P) {
    var G = GS[theme] || GS['gs-rainbow'], acc = G.acc, rain = !!G.rain, k, a, c, s;
    svg.setAttribute('viewBox', '-310 -310 620 620');
    svg.setAttribute('fill', 'none');
    svg.setAttribute('stroke-linejoin', 'round');
    el('path', { d: oct(300), fill: 'none', stroke: G.gbs, 'stroke-width': 3 }, svg);
    el('path', { d: oct(262), fill: 'none', stroke: G.gbs, 'stroke-width': 1.5 }, svg);
    el('circle', { r: 232, fill: 'none', stroke: G.gbs, 'stroke-width': 2 }, svg);
    if (rain) for (k = 0; k < 70; k++) { var r = 20 + rnd(k, 1) * 150, an = rnd(k, 2) * 6.283; el('circle', { cx: f(r * Math.cos(an)), cy: f(r * Math.sin(an)), r: f(1.2 + rnd(k, 3) * 3.4), fill: RAINBOW[Math.floor(rnd(k, 4) * 12)], stroke: 'none' }, svg); }
    function deco(d, st, w, op, fl) { el('path', { d: d, stroke: st, 'stroke-width': w, opacity: op, fill: fl || 'none' }, svg); }
    function txt(t, x, y, ang, z, col, ls) { var e = el('text', { x: 0, y: 0, 'text-anchor': 'middle', fill: col, stroke: 'none', 'font-size': z, 'letter-spacing': ls, 'font-weight': 600, 'font-family': P.font, transform: 'translate(' + f(x) + ' ' + f(y) + ') rotate(' + ang + ')' }, svg); e.textContent = t; }
    var deco2 = [];
    if (theme === 'gs-rainbow') {
      deco(ticks(224, 230, 60, 0), '#cfd3d6', 1.5, 0.55);
      var pal = ['#ff4d4d', '#ffb81a', '#2ee65a', '#1ab8e6'], lbl = [['ADJUST', -176, -182, -45], ['LIGHT', 176, -182, 45], ['MODE', -176, 182, 45], ['START', 176, 182, -45]];
      for (k = 0; k < 4; k++) txt(lbl[k][0], lbl[k][1], lbl[k][2], lbl[k][3], 24, pal[k], 2);
      txt('PROTECTION', 0, 254, 0, 24, '#ffb81a', 5);
      deco2.push([ring(-98, 40, 66), '#ffb81a', 2, 0.9]);
    } else if (theme === 'gs-violet') {
      [100, 140, 180].forEach(function (rr) { deco(ring(0, 0, rr), acc, 1, 0.16); });
      deco(ticks(220, 228, 60, 5), acc, 2, 0.8); deco(ring(0, 0, 214), acc, 1.5, 0.5);
      txt('WR 20BAR', 48, 56, 0, 11, '#9aa0a8', 2);
      var dots = ''; for (k = 0; k < 6; k++) { a = k * Math.PI / 3; dots += ring(-98 + 50 * Math.cos(a), 40 + 50 * Math.sin(a), 2.2); }
      deco2.push([dots, acc, 1, 1, acc], [ring(-98, 40, 66), acc, 2, 0.8]);
    } else if (theme === 'gs-red') {
      deco(ring(0, 0, 206), acc, 2, 0.9); deco(ticks(214, 232, 60, 5), '#e9eaec', 1.5, 0.8);
      var big = ''; for (k = 0; k < 60; k += 5) { a = k * Math.PI / 30; big += 'M' + f(212 * Math.cos(a)) + ' ' + f(212 * Math.sin(a)) + 'L' + f(232 * Math.cos(a)) + ' ' + f(232 * Math.sin(a)); }
      deco(big, acc, 5, 1);
      txt('TOUGH SOLAR', 0, -94, 0, 11, '#9aa0a8', 3);
      deco2.push([ring(-98, 40, 66), acc, 2.5, 0.95], [ring(-98, 40, 30), '#3a3d42', 1.5, 1]);
    } else {
      var sun = ''; for (k = 0; k < 150; k++) { a = k * 2 * Math.PI / 150; sun += 'M' + f(24 * Math.cos(a)) + ' ' + f(24 * Math.sin(a)) + 'L' + f(226 * Math.cos(a)) + ' ' + f(226 * Math.sin(a)); }
      deco(sun, '#ffffff', 0.7, 0.09); deco(ring(0, 0, 228), '#14231a', 6, 0.55); deco(ticks(220, 226, 60, 0), '#d9e2dc', 1.2, 0.6);
      txt('CASIO', 0, -96, 0, 14, '#dfe5e1', 3); txt('WR 20BAR', 50, 56, 0, 11, '#dfe5e1', 2);
      deco2.push([ring(-98, 40, 66), '#c9ced1', 2, 1], [ring(-98, 40, 52), '#14231a', 1, 0.7], [ring(-98, 40, 40), '#14231a', 1, 0.7], [ring(-98, 40, 28), '#14231a', 1, 0.7]);
    }
    for (k = 0; k < 8; k++) {
      a = (22.5 + 45 * k) * Math.PI / 180;
      var bg = el('g', { transform: 'translate(' + f(268 * Math.cos(a)) + ' ' + f(268 * Math.sin(a)) + ')' }, svg);
      el('circle', { r: 12, fill: G.gbs, stroke: '#000', 'stroke-width': 1.5 }, bg); el('path', { d: 'M-6 0H6', stroke: '#000', 'stroke-width': 2 }, bg);
    }
    for (k = 0; k < 12; k++) {
      a = (k * 30 - 90) * Math.PI / 180; c = Math.cos(a); s = Math.sin(a);
      var bigk = k % 3 === 0, r1 = bigk ? 168 : 180;
      el('line', { x1: f(r1 * c), y1: f(r1 * s), x2: f(214 * c), y2: f(214 * s), stroke: rain ? RAINBOW[k] : acc, 'stroke-width': bigk ? 24 : 18 }, svg);
    }
    var gt = el('text', { x: 0, y: -122, 'text-anchor': 'middle', 'font-family': P.font, 'font-weight': 700, 'font-size': 28, 'letter-spacing': 5, fill: '#e9eaec', stroke: 'none' }, svg); gt.textContent = 'G-SHOCK';
    var sub = el('g', { transform: 'translate(-98 40)' }, svg);
    el('circle', { r: 62, fill: '#050506', stroke: G.gbs, 'stroke-width': 2 }, sub);
    var st = ''; for (k = 0; k < 12; k++) { a = k * Math.PI / 6; c = Math.cos(a); s = Math.sin(a); var rr1 = k % 3 ? 52 : 46; st += 'M' + f(rr1 * c) + ' ' + f(rr1 * s) + 'L' + f(58 * c) + ' ' + f(58 * s); }
    el('path', { d: st, stroke: '#aeb2b8', 'stroke-width': 2 }, sub);
    var subHand = el('g', null, sub); el('path', { d: 'M0 8V-48', stroke: rain ? '#ffb81a' : acc, 'stroke-width': 3 }, subHand);
    el('circle', { r: 5, fill: rain ? '#ffb81a' : acc, stroke: 'none' }, sub);
    for (k = 0; k < deco2.length; k++) deco(deco2[k][0], deco2[k][1], deco2[k][2], deco2[k][3], deco2[k][4]);

    var lcd = el('g', { transform: 'translate(48 108)' }, svg);
    el('rect', { x: -76, y: -44, width: 152, height: 88, fill: '#06070a', stroke: G.gbs, 'stroke-width': 2 }, lcd);
    el('rect', { x: -70, y: -38, width: 140, height: 76, fill: 'none', stroke: '#1d2024', 'stroke-width': 1 }, lcd);
    var dateTxt = el('text', { x: -70, y: -26, 'font-family': P.font, 'font-size': 9, 'letter-spacing': 0.8, fill: G.gl, stroke: 'none' }, lcd);
    function small(t, x, y, anchor, fill) { var e = el('text', { x: x, y: y, 'text-anchor': anchor || 'start', 'font-family': P.font, 'font-size': 9, fill: fill || G.gl, stroke: 'none' }, lcd); e.textContent = t; }
    small('DST', 64, -26, 'end', '#7d838c'); small('24H', 64, -8, 'end', '#7d838c'); small('MUTE', -64, 34, 'start', '#7d838c'); small('ALM', -14, 34); small('SIG', 30, 34, 'start', '#7d838c'); small('HND', 64, 34, 'end', '#7d838c');
    el('path', { d: 'M-26 29 h28', stroke: G.gl, 'stroke-width': 1.5 }, lcd);
    var segG = el('g', { transform: 'skewX(-7)', stroke: 'none' }, lcd), segs = [];
    var hourG = el('g', { fill: G.gh, stroke: G.ghs, 'stroke-width': 3 }, svg);
    el('path', { d: 'M-12 30 L-9 -20 L0 -120 L9 -20 L12 30Z' }, hourG); el('path', { d: 'M0 -30 V-100', stroke: rain ? '#ffb81a' : acc, 'stroke-width': 3 }, hourG);
    var minG = el('g', { fill: G.gh, stroke: G.ghs, 'stroke-width': 3 }, svg);
    el('path', { d: 'M-10 30 L-7 -20 L0 -196 L7 -20 L10 30Z' }, minG); el('path', { d: 'M0 -40 V-170', stroke: rain ? '#ffb81a' : acc, 'stroke-width': 3 }, minG);
    el('circle', { r: 14, fill: '#cfd3d6', stroke: '#0a0a0a', 'stroke-width': 3 }, svg);

    var lastKey = '';
    return {
      tick: function (t, H, M, S) {
        var m = M + S / 60, hh = (H % 12) + m / 60;
        hourG.setAttribute('transform', 'rotate(' + f(hh * 30) + ')');
        minG.setAttribute('transform', 'rotate(' + f(m * 6) + ')');
        subHand.setAttribute('transform', 'rotate(' + f(S * 6) + ')');
        var key = p2(H) + p2(M) + p2(Math.floor(S));
        if (key !== lastKey) {
          lastKey = key;
          var d = new Date(), days = ['SUN', 'MON', 'TUE', 'WED', 'THU', 'FRI', 'SAT'];
          dateTxt.textContent = days[d.getDay()] + ' ' + d.getDate();
          var sg = lcdSegs(H, M, Math.floor(S), G.gl, 'rgba(217,223,216,0.07)'), i;
          while (segs.length < sg.length) segs.push(el('path', { stroke: 'none' }, segG));
          for (i = 0; i < sg.length; i++) { segs[i].setAttribute('d', sg[i].d); segs[i].setAttribute('fill', sg[i].f); }
        }
      }
    };
  }

  // ---- публичный интерфейс ----
  function create(container, options) {
    options = options || {};
    var state = { theme: options.theme || 'brass', numerals: options.numerals || 'roman', timer: null, view: null, svg: null };

    function hms(t) { var d = new Date(t); return [d.getHours(), d.getMinutes(), d.getSeconds() + d.getMilliseconds() / 1000]; }
    function render() {
      container.innerHTML = '';
      var svg = el('svg', { style: 'display:block;width:100%;height:100%' });
      var theme = state.theme, P = palette(RAMPS[theme] ? theme : 'brass');
      P.font = options.font || '"Helvetica Neue", Helvetica, Arial, sans-serif';
      state.view = GS[theme] ? buildGShock(svg, theme, P) : buildSteam(svg, RAMPS[theme] ? theme : 'brass', state.numerals, P);
      container.appendChild(svg);
      state.svg = svg;
      frame();
    }
    function frame() { var t = Date.now(), h = hms(t); state.view.tick(t, h[0], h[1], h[2]); }
    function start() { if (!state.timer) state.timer = setInterval(function () { if (!document.hidden) frame(); }, options.interval || 40); }

    render();
    start();
    return {
      setTheme: function (theme) { if (theme !== state.theme) { state.theme = theme; render(); } },
      setNumerals: function (n) { if (n !== state.numerals) { state.numerals = n; render(); } },
      destroy: function () { if (state.timer) clearInterval(state.timer); state.timer = null; container.innerHTML = ''; }
    };
  }

  // цвета для блоков заставки (погода, показатели, факты): текст, приглушённый, линия, акцент, предупреждение
  function colors(theme) {
    if (GS[theme]) {
      var G = GS[theme], green = theme === 'gs-green';
      return { text: green ? '#f1f5f2' : '#e6e7e9', muted: green ? '#c9d6ce' : '#9aa0a8', line: 'rgba(255,255,255,0.22)', accent: G.acc, warn: green ? '#ff8a80' : '#ff5a52' };
    }
    if (!RAMPS[theme]) return null;
    var P = palette(theme);
    if (theme === 'blueprint') return { text: '#2b4259', muted: '#46698c', line: 'rgba(89,128,166,0.4)', accent: '#5980a6', warn: '#c0443c' };
    return { text: P.a8, muted: P.a7, line: 'rgba(255,255,255,0.16)', accent: P.a6, warn: '#e5644b' };
  }

  global.DPClocks = { create: create, colors: colors, themes: ['brass', 'night', 'mono', 'halloween', 'blueprint', 'gs-rainbow', 'gs-violet', 'gs-red', 'gs-green'] };
})(window);
