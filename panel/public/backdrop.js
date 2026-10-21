/* DeckPanel: анимированный фон тем для Lite (iPad 2): облегчённая версия ThemeBackdrop из панели. ES5, без размытия и фильтров.
 *   var bg = DPBackdrop.create(element, 'brass');   bg.setTheme('night');   bg.destroy();
 * Рисует шестерни, звёзды, угольки, летучих мышей, радужные частицы и бегущую линию. Кадры раз в 120 мс, пока вкладка видна.
 */
(function (global) {
  'use strict';
  var NS = 'http://www.w3.org/2000/svg';
  var ACCENT = { brass: '#b08040', night: '#6a869f', mono: '#bdbdbd', halloween: '#f08a24', blueprint: '#5980a6', 'gs-rainbow': '#ffb81a', 'gs-violet': '#a66bf0', 'gs-red': '#e03a3a', 'gs-green': '#aeb4b9' };
  var RAINBOW = ['#ff4d4d', '#ff7a1a', '#ffb81a', '#e6e61a', '#8ce61a', '#2ee65a', '#1ae6b8', '#1ab8e6', '#1a6ee6', '#6a4de6', '#a64de6', '#e64da6'];
  function rnd(i, k) { var x = Math.sin(i * 127.1 + k * 311.7) * 43758.5453; return x - Math.floor(x); }
  function f(n) { return n.toFixed(1); }

  function gearPath(T, r) {
    var P = 2 * Math.PI / T, ro = r + r * 0.04 + 2, rr = r - r * 0.06 - 2, o = '', k, j, c, pts, q;
    for (k = 0; k < T; k++) {
      c = k * P; pts = [[rr, c - 0.45 * P], [ro, c - 0.2 * P], [ro, c + 0.2 * P], [rr, c + 0.45 * P]];
      for (j = 0; j < 4; j++) { q = pts[j]; o += (k === 0 && j === 0 ? 'M' : 'L') + f(q[0] * Math.cos(q[1])) + ' ' + f(q[0] * Math.sin(q[1])); }
    }
    var ri = rr * 0.78;
    return o + 'Z' + 'M' + f(ri) + ' 0A' + f(ri) + ' ' + f(ri) + ' 0 1 0 ' + f(-ri) + ' 0A' + f(ri) + ' ' + f(ri) + ' 0 1 0 ' + f(ri) + ' 0Z';
  }
  function chain(defs) {
    defs.forEach(function (g) {
      g.r = g.T * 5;
      if (g.p !== undefined) { var p = defs[g.p], a = g.a * Math.PI / 180, d = p.r + g.r; g.x = p.x + d * Math.cos(a); g.y = p.y + d * Math.sin(a); g.ar = a; }
      g.path = gearPath(g.T, g.r); g.h = f(g.r * 0.2);
    });
    return defs;
  }
  var SET1 = chain([{ T: 40, x: 90, y: 860 }, { p: 0, a: -30, T: 26 }, { p: 1, a: -75, T: 34 }, { p: 2, a: -20, T: 20 }]);
  var SET2 = chain([{ T: 46, x: 1520, y: 60 }, { p: 0, a: 150, T: 30 }, { p: 1, a: 100, T: 22 }, { p: 1, a: 200, T: 36 }]);
  function rotations(sec, defs, speed) {
    var rot = [];
    defs.forEach(function (g, i) {
      if (g.p === undefined) rot[i] = sec * speed;
      else { var ap = g.ar * 180 / Math.PI; rot[i] = ap + 180 + 180 / g.T - (defs[g.p].T / g.T) * (rot[g.p] - ap); }
    });
    return rot;
  }

  function create(host, theme) {
    var state = { theme: theme, timer: null, nodes: [], t0: Date.now() };
    var root = document.createElement('div');
    root.style.cssText = 'position:absolute;left:0;top:0;right:0;bottom:0;overflow:hidden;pointer-events:none';
    host.insertBefore(root, host.firstChild);
    var svg = document.createElementNS(NS, 'svg');
    svg.setAttribute('viewBox', '0 0 1600 900'); svg.setAttribute('preserveAspectRatio', 'xMidYMid slice');
    svg.style.cssText = 'position:absolute;left:0;top:0;width:100%;height:100%';
    svg.setAttribute('fill', 'none'); svg.setAttribute('stroke-width', '1.5'); svg.setAttribute('stroke-linejoin', 'round');
    root.appendChild(svg);
    var parts = [], gearNodes = [], batNodes = [];

    function dot() { var d = document.createElement('div'); d.style.position = 'absolute'; d.style.borderRadius = '50%'; root.insertBefore(d, svg); parts.push(d); return d; }
    function build() {
      var i;
      while (root.firstChild !== svg) root.removeChild(root.firstChild);
      parts = []; gearNodes = []; batNodes = [];
      while (svg.firstChild) svg.removeChild(svg.firstChild);
      var th = state.theme, col = ACCENT[th] || '#b08040';
      svg.setAttribute('stroke', col);
      if (th === 'brass' || th === 'mono' || th === 'blueprint') {
        [SET1, SET2].forEach(function (set) {
          set.forEach(function () {
            var g = document.createElementNS(NS, 'g'); g.setAttribute('opacity', th === 'brass' ? 0.3 : 0.2);
            var pth = document.createElementNS(NS, 'path'); var c = document.createElementNS(NS, 'circle');
            g.appendChild(pth); g.appendChild(c); svg.appendChild(g); gearNodes.push({ g: g, path: pth, circle: c });
          });
        });
        var idx = 0;
        [SET1, SET2].forEach(function (set) { set.forEach(function (gr) { gearNodes[idx].path.setAttribute('d', gr.path); gearNodes[idx].circle.setAttribute('r', gr.h); idx++; }); });
      }
      if (th === 'night') for (i = 0; i < 40; i++) { var s = dot(), sz = 1 + rnd(i, 1) * 2; s.style.cssText += ';left:' + f(rnd(i, 2) * 100) + '%;top:' + f(rnd(i, 3) * 100) + '%;width:' + f(sz) + 'px;height:' + f(sz) + 'px;background:#9db6cc'; }
      if (th === 'mono') for (i = 0; i < 24; i++) { var m = dot(); m.style.cssText += ';width:2px;height:2px;background:#bdbdbd'; }
      if (th === 'halloween') {
        var moon = dot(); moon.style.cssText += ';right:8%;top:-18%;width:60vmin;height:60vmin;background:radial-gradient(circle,rgba(241,213,74,0.22),rgba(241,213,74,0) 68%)';
        for (i = 0; i < 12; i++) { var e = dot(), es = 3 + rnd(i, 3) * 4; e.style.cssText += ';width:' + f(es) + 'px;height:' + f(es) + 'px;background:#ff8a2a;box-shadow:0 0 8px 2px #ff7a1a'; }
        for (i = 0; i < 5; i++) {
          var bg = document.createElementNS(NS, 'g'); bg.setAttribute('fill', '#0d1517'); bg.setAttribute('stroke', '#ffb35c'); bg.setAttribute('stroke-width', '1');
          var bp = document.createElementNS(NS, 'path'); bp.setAttribute('d', 'M0 0C-8-10-22-10-30-2C-24-4-18 0-14 6C-10 2-5 4 0 10C5 4 10 2 14 6C18 0 24-4 30-2C22-10 8-10 0 0Z');
          bg.appendChild(bp); svg.appendChild(bg); batNodes.push(bg);
        }
      }
      if (th.indexOf('gs-') === 0) {
        var hatch = dot(); hatch.style.cssText += ';left:0;top:0;right:0;bottom:0;border-radius:0;background-image:repeating-linear-gradient(45deg,rgba(255,255,255,0.035) 0,rgba(255,255,255,0.035) 2px,transparent 2px,transparent 22px)';
        if (th === 'gs-rainbow') for (i = 0; i < 16; i++) { var rb = dot(), rs = 4 + rnd(i, 3) * 9; rb.style.cssText += ';width:' + f(rs) + 'px;height:' + f(rs) + 'px;background:' + RAINBOW[i % 12]; }
        else { var line = dot(); line.style.cssText += ';left:0;right:0;height:3px;border-radius:0;background:' + col + ';box-shadow:0 0 14px ' + col; }
      }
      if (th === 'blueprint') {
        var gr = dot(); gr.style.cssText += ';left:-48px;top:-48px;right:-48px;bottom:-48px;border-radius:0;background-image:linear-gradient(rgba(89,128,166,0.25) 1px,transparent 1px),linear-gradient(90deg,rgba(89,128,166,0.25) 1px,transparent 1px);background-size:48px 48px';
      }
    }
    function frame() {
      var sec = (Date.now() - state.t0) / 1000, th = state.theme, i, idx = 0;
      if (gearNodes.length) {
        [[SET1, 4], [SET2, -3.5]].forEach(function (pair) {
          var rot = rotations(sec, pair[0], th === 'brass' ? pair[1] : pair[1] * 0.8);
          pair[0].forEach(function (gr, k) { gearNodes[idx++].g.setAttribute('transform', 'translate(' + f(gr.x) + ' ' + f(gr.y) + ') rotate(' + f(rot[k]) + ')'); });
        });
      }
      if (th === 'night') for (i = 0; i < parts.length; i++) parts[i].style.opacity = f(0.15 + 0.85 * Math.abs(Math.sin(sec * (0.4 + rnd(i, 4) * 0.9) + i * 7)));
      if (th === 'mono') for (i = 0; i < parts.length; i++) { parts[i].style.left = f((rnd(i, 1) * 100 + sec * (0.4 + rnd(i, 2) * 0.8)) % 100) + '%'; parts[i].style.top = f((rnd(i, 3) * 100 + sec * 0.3) % 100) + '%'; parts[i].style.opacity = f(0.1 + 0.3 * rnd(i, 5)); }
      if (th === 'halloween') {
        for (i = 1; i < parts.length; i++) {
          var k = i - 1, p = (sec * (0.02 + rnd(k, 1) * 0.03) + rnd(k, 2)) % 1;
          parts[i].style.left = f(rnd(k, 4) * 100 + Math.sin(sec * 0.8 + k) * 3) + '%'; parts[i].style.top = f(104 - p * 112) + '%';
          parts[i].style.opacity = f(Math.sin(p * Math.PI) * (0.5 + 0.5 * Math.sin(sec * 3 + k)));
        }
        for (i = 0; i < batNodes.length; i++) {
          var sp = 0.012 + rnd(i, 1) * 0.01, bp2 = (sec * sp + rnd(i, 2)) % 1, dir = i % 2 ? -1 : 1;
          var x = dir > 0 ? -120 + bp2 * 1840 : 1720 - bp2 * 1840, y = 120 + rnd(i, 3) * 460 + Math.sin(bp2 * 20 + i) * 40, fl = 0.35 + 0.65 * Math.abs(Math.sin(sec * 9 + i * 2));
          batNodes[i].setAttribute('transform', 'translate(' + f(x) + ' ' + f(y) + ') scale(' + f(dir * (1.3 + rnd(i, 4))) + ' ' + f(fl * (1.3 + rnd(i, 4))) + ')');
        }
      }
      if (th.indexOf('gs-') === 0) {
        parts[0].style.backgroundPosition = f(sec * 9) + 'px 0';
        if (th === 'gs-rainbow') for (i = 1; i < parts.length; i++) {
          var kk = i - 1, pp = (sec * (0.015 + rnd(kk, 1) * 0.02) + rnd(kk, 2)) % 1;
          parts[i].style.left = f(rnd(kk, 4) * 100 + Math.sin(sec * 0.6 + kk) * 2) + '%'; parts[i].style.top = f(104 - pp * 110) + '%'; parts[i].style.opacity = f(Math.sin(pp * Math.PI) * 0.7);
        } else parts[1].style.top = f(((sec / 7) % 1) * 120 - 10) + '%';
      }
      if (th === 'blueprint') { var o = (sec * 6) % 48; parts[0].style.webkitTransform = parts[0].style.transform = 'translate(' + f(o) + 'px,' + f(o) + 'px)'; }
    }
    build(); frame();
    state.timer = setInterval(function () { if (!document.hidden) frame(); }, 120);
    return {
      setTheme: function (t) { if (t !== state.theme) { state.theme = t; build(); frame(); } },
      destroy: function () { clearInterval(state.timer); if (root.parentNode) root.parentNode.removeChild(root); }
    };
  }

  global.DPBackdrop = { create: create, themes: ['brass', 'night', 'mono', 'halloween', 'blueprint', 'gs-rainbow', 'gs-violet', 'gs-red', 'gs-green'] };
})(window);
