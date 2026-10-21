/* Shared live instrument for the full panel and iOS 9 Lite. ES5, capped at 30 fps. */
(function (global) {
  'use strict';
  var artwork = new Image(), ready = false, instances = [];
  var legacyHome = !!(global.navigator && global.navigator.standalone && /OS [5-9]_/.test(global.navigator.userAgent || ''));
  var request = !legacyHome && (global.requestAnimationFrame || global.webkitRequestAnimationFrame) || function (fn) { return setTimeout(function () { fn(Date.now()); }, 1000 / 30); };
  var cancel = !legacyHome && (global.cancelAnimationFrame || global.webkitCancelAnimationFrame) || clearTimeout;
  var FRAME_MS = 1000 / 30;

  function point(mark, radius) {
    var angle = (-90 + mark / 18 * 65) * Math.PI / 180;
    return { x: 200 + Math.cos(angle) * radius, y: 204 + Math.sin(angle) * radius };
  }

  function drawFace(canvas) {
    var c = canvas.getContext('2d');
    if (!c) return;
    c.setTransform(1, 0, 0, 1, 0, 0); c.clearRect(0, 0, canvas.width, canvas.height);
    var size = Math.min(canvas.width, canvas.height), scale = size / 400;
    c.setTransform(scale, 0, 0, scale, (canvas.width - size) / 2, (canvas.height - size) / 2);
    if (ready) c.drawImage(artwork, 0, 0, 400, 400);
    else {
      c.fillStyle = '#252a24'; c.beginPath(); c.arc(200, 200, 188, 0, Math.PI * 2); c.fill();
      c.fillStyle = '#eee4ba'; c.beginPath(); c.arc(200, 204, 160, Math.PI, 0); c.closePath(); c.fill();
    }
    c.save(); c.lineCap = 'butt';
    c.beginPath(); c.arc(200, 204, 159, (-90 + 6 / 18 * 65) * Math.PI / 180, -25 * Math.PI / 180);
    c.strokeStyle = '#c44f3e'; c.lineWidth = 8; c.globalAlpha = .8; c.stroke(); c.globalAlpha = 1;
    for (var mark = -18; mark <= 18; mark++) {
      var major = mark % 6 === 0, a = point(mark, major ? 145 : mark % 3 === 0 ? 149 : 152), b = point(mark, 158);
      c.strokeStyle = mark >= 6 ? '#95382e' : '#373b35'; c.lineWidth = major ? 1.8 : .8;
      c.beginPath(); c.moveTo(a.x, a.y); c.lineTo(b.x, b.y); c.stroke();
      if (major) {
        var label = point(mark, 130); c.fillStyle = c.strokeStyle; c.textAlign = 'center'; c.textBaseline = 'middle';
        c.font = (mark === 0 ? 'bold 18px' : '13px') + ' Arial, sans-serif';
        c.fillText((mark > 0 ? '+' : '') + mark, label.x, label.y);
      }
    }
    c.textAlign = 'center'; c.textBaseline = 'alphabetic'; c.fillStyle = '#343b31';
    c.font = '27px Georgia, serif'; c.fillText('VU', 200, 148);
    c.fillStyle = '#626956'; c.font = '9px Arial, sans-serif'; c.fillText('0 VU = −18 dBFS', 200, 169);
    c.fillStyle = '#c0b58e'; c.font = 'bold 12px Arial, sans-serif'; c.fillText('D E C K P A N E L', 200, 267);
    c.fillStyle = '#9b9b80'; c.font = '8px Arial, sans-serif'; c.fillText('A U D I O   L E V E L   /   P E A K', 200, 285);
    c.restore();
  }

  function drawPointer(c, fast) {
    if (!fast) { c.shadowColor = 'rgba(0,0,0,.3)'; c.shadowBlur = 2; c.shadowOffsetX = 1; c.shadowOffsetY = 2; }
    c.fillStyle = '#131713'; c.beginPath(); c.moveTo(-3, 16); c.lineTo(-1, -149); c.lineTo(1, -149); c.lineTo(3, 16); c.closePath(); c.fill();
  }

  function drawNeedle(c, value, fast, pivotImage, pointerImage) {
    var vu = value * .6 - 60 + 18, angle = Math.max(-18, Math.min(18, vu)) / 18 * 65 * Math.PI / 180;
    c.save(); c.translate(200, 204); c.rotate(angle);
    if (pointerImage) c.drawImage(pointerImage, -8, -155, 16, 178); else drawPointer(c, fast);
    c.restore();
    if (pivotImage) c.drawImage(pivotImage, 188, 192, 24, 24);
    else drawPivot(c, 200, 204);
  }

  function drawPivot(c, x, y) {
    var pivot = c.createRadialGradient(x - 3, y - 3, 1, x, y, 10);
    pivot.addColorStop(0, '#777d6d'); pivot.addColorStop(.35, '#30382e'); pivot.addColorStop(1, '#111810');
    c.fillStyle = pivot; c.beginPath(); c.arc(x, y, 10, 0, Math.PI * 2); c.fill();
    c.strokeStyle = '#6d725f'; c.lineWidth = 1; c.stroke();
  }

  function readout(value, hasData) {
    return !hasData ? 'НЕТ ДАННЫХ' : value < .05 ? '≤ −60 dBFS' : (value * .6 - 60).toFixed(1) + ' dBFS';
  }

  function drawReadout(c, value, hasData) {
    c.textAlign = 'center'; c.textBaseline = 'alphabetic';
    c.fillStyle = hasData ? '#e6dfbd' : '#a5a58f'; c.font = '13px Arial, sans-serif';
    c.fillText(readout(value, hasData), 200, 308);
  }

  function draw(canvas, value, hasData, face) {
    var c = canvas.getContext('2d');
    if (!c) return;
    c.setTransform(1, 0, 0, 1, 0, 0); c.clearRect(0, 0, canvas.width, canvas.height);
    c.drawImage(face, 0, 0);
    var size = Math.min(canvas.width, canvas.height), scale = size / 400;
    c.setTransform(scale, 0, 0, scale, (canvas.width - size) / 2, (canvas.height - size) / 2);
    c.save(); drawNeedle(c, value, false); drawReadout(c, value, hasData);
    c.restore();
  }

  function create(canvas) {
    var target = 0, current = 0, hasData = false, handle = null, lastFrame = null, remaining = 0, destroyed = false, lastPaintAt = Date.now();
    var face = global.document.createElement('canvas');
    var needle = null, pivot = null, pointerImage = null, oldPosition = null, readText = null, readAt = 0, frameTimes = [];
    function setupNeedle() {
      if (!canvas.parentNode) return;
      var parent = canvas.parentNode;
      if (!needle) {
        if (global.getComputedStyle && global.getComputedStyle(parent).position === 'static') {
          oldPosition = parent.style.position; parent.style.position = 'relative';
        }
        needle = global.document.createElement('canvas'); needle.setAttribute('data-meter-needle', ''); needle.setAttribute('aria-hidden', 'true');
        needle.style.position = 'absolute'; needle.style.pointerEvents = 'none'; parent.appendChild(needle);
        pivot = global.document.createElement('canvas'); pointerImage = global.document.createElement('canvas');
      }
      var size = Math.min(canvas.width, canvas.height), scale = size / 400;
      pivot.width = pivot.height = Math.max(24, Math.ceil(24 * scale));
      var pc = pivot.getContext('2d'); pc.setTransform(pivot.width / 24,0,0,pivot.height / 24,0,0); drawPivot(pc,12,12);
      pointerImage.width = Math.max(16, Math.ceil(16 * scale)); pointerImage.height = Math.max(178, Math.ceil(178 * scale));
      var pointerContext = pointerImage.getContext('2d');
      pointerContext.setTransform(pointerImage.width / 16,0,0,pointerImage.height / 178,0,0); pointerContext.translate(8,155); drawPointer(pointerContext,legacyHome);
      var cssWidth = global.getComputedStyle ? parseFloat(global.getComputedStyle(canvas).width) : 0;
      var ratio = canvas.width / Math.max(1, cssWidth || canvas.getBoundingClientRect().width);
      needle.width = Math.max(1, Math.ceil(316 * scale)); needle.height = Math.max(1, Math.ceil(192 * scale));
      needle.style.left = ((canvas.offsetLeft || 0) + ((canvas.width - size) / 2 + 42 * scale) / ratio) + 'px';
      needle.style.top = ((canvas.offsetTop || 0) + ((canvas.height - size) / 2 + 36 * scale) / ratio) + 'px';
      needle.style.width = needle.width / ratio + 'px'; needle.style.height = needle.height / ratio + 'px';
    }
    function paintFast() {
      var size = Math.min(canvas.width, canvas.height), scale = size / 400;
      var c = needle.getContext('2d');
      c.setTransform(1, 0, 0, 1, 0, 0); c.clearRect(0, 0, needle.width, needle.height);
      c.setTransform(scale, 0, 0, scale, -42 * scale, -36 * scale);
      drawNeedle(c, current, true, pivot, pointerImage);
      var text = readout(current, hasData), now = Date.now();
      if (readText === null || (text !== readText && now - readAt >= 200)) {
        readText = text; readAt = now;
        var ox = (canvas.width - size) / 2, oy = (canvas.height - size) / 2;
        var x = Math.floor(ox + 52 * scale), y = Math.floor(oy + 289 * scale), w = Math.ceil(296 * scale), h = Math.ceil(30 * scale);
        var base = canvas.getContext('2d'); base.setTransform(1, 0, 0, 1, 0, 0);
        base.clearRect(x, y, w, h); base.drawImage(face, x, y, w, h, x, y, w, h);
        base.setTransform(scale, 0, 0, scale, ox, oy); drawReadout(base, current, hasData);
      }
    }
    function paint() {
      if (destroyed) return;
      lastPaintAt = Date.now();
      if (needle) paintFast(); else draw(canvas, current, hasData, face);
    }
    function rebuild() {
      if (destroyed) return;
      face.width = canvas.width; face.height = canvas.height; drawFace(face); setupNeedle();
      if (needle) {
        var base = canvas.getContext('2d'); base.setTransform(1, 0, 0, 1, 0, 0);
        base.clearRect(0, 0, canvas.width, canvas.height); base.drawImage(face, 0, 0); readText = null;
      }
      paint();
    }
    function queue() { if (handle === null && !destroyed) handle = request.call(global, frame); }
    function frame(now) {
      handle = null;
      if (destroyed) return;
      if (lastFrame !== null && now - lastFrame < FRAME_MS - .7) { queue(); return; }
      var dt = lastFrame === null ? FRAME_MS : Math.min(100, now - lastFrame); lastFrame = now;
      // Быстрая атака и мягкий возврат, независимо от частоты сообщений WebSocket.
      current += (target - current) * (1 - Math.exp(-dt / (target > current ? 90 : 180)));
      if (Math.abs(target - current) < .02) current = target;
      paint(); remaining--;
      frameTimes.push(Date.now());
      while (frameTimes.length && frameTimes[0] <= Date.now() - 1000) frameTimes.shift();
      if (remaining > 0 || current !== target) queue(); else lastFrame = null;
    }
    var instance = {
      setLevel: function (value) {
        if (handle !== null && Date.now() - lastPaintAt > 1000) { cancel.call(global, handle); handle = null; lastFrame = null; }
        var nextHasData = typeof value === 'number' && isFinite(value);
        var next = nextHasData ? Math.max(0, Math.min(100, value)) : 0;
        if (hasData === nextHasData && target === next) { if (current !== target) queue(); return; }
        hasData = nextHasData; target = next;
        remaining = Math.max(remaining, 14); queue();
      },
      resize: function () {
        var rect = canvas.getBoundingClientRect(), ratio = Math.min(global.devicePixelRatio || 1, 2);
        canvas.width = Math.max(1, Math.round(rect.width * ratio)); canvas.height = Math.max(1, Math.round(rect.height * ratio)); rebuild();
      },
      redraw: rebuild,
      stats: function () {
        var now = Date.now();
        while (frameTimes.length && frameTimes[0] <= now - 1000) frameTimes.shift();
        return { fps: frameTimes.length, active: handle !== null };
      },
      resume: function () {
        if (destroyed) return;
        if (handle !== null) cancel.call(global, handle);
        handle = null; lastFrame = null; remaining = Math.max(remaining, 14); paint(); queue();
      },
      destroy: function () {
        destroyed = true;
        if (handle !== null) cancel.call(global, handle);
        global.removeEventListener('resize', instance.resize, false);
        if (needle && needle.parentNode) needle.parentNode.removeChild(needle);
        if (oldPosition !== null && canvas.parentNode) canvas.parentNode.style.position = oldPosition;
        var i = instances.indexOf(instance); if (i >= 0) instances.splice(i, 1);
      }
    };
    instances.push(instance); global.addEventListener('resize', instance.resize, false); instance.resize();
    return instance;
  }

  artwork.onload = function () { ready = true; instances.forEach(function (meter) { meter.redraw(); }); };
  artwork.src = '/textures/vintage-meter-face.png';
  function resumeMeters() {
    if (!global.document.hidden && !global.document.webkitHidden) instances.forEach(function (meter) { meter.resume(); });
  }
  global.addEventListener('pageshow', resumeMeters, false);
  global.addEventListener('focus', resumeMeters, false);
  global.document.addEventListener('visibilitychange', resumeMeters, false);
  global.document.addEventListener('webkitvisibilitychange', resumeMeters, false);
  global.DeckPanelMeter = { create: create, fps: 30, revision: 4 };
})(window);
