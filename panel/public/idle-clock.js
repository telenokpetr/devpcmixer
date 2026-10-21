/* Shared inactivity controller; ES5 for the iPad 2 client. */
(function (global) {
  'use strict';
  function create(options) {
    var timeout = options.timeout || 60000, last = Date.now(), timer = null, active = false, destroyed = false;
    var held = {}, keys = {}, touches = 0, document = global.document;
    var events = global.PointerEvent ? ['pointermove', 'pointerdown', 'pointerup', 'pointercancel'] : ['mousemove', 'mousedown', 'mouseup', 'touchstart', 'touchmove', 'touchend', 'touchcancel'];
    events = events.concat(['keydown', 'keyup', 'wheel', 'scroll']);
    function arm(delay) { clearTimeout(timer); if (!destroyed) timer = setTimeout(check, delay); }
    function busy() {
      for (var key in held) if (held.hasOwnProperty(key)) return true;
      for (var code in keys) if (keys.hasOwnProperty(code)) return true;
      return touches > 0;
    }
    function show() {
      if (active || destroyed) return;
      clearTimeout(timer); timer = null; active = true; options.show();
    }
    function wake() {
      if (destroyed) return;
      last = Date.now();
      if (active) { active = false; held = {}; keys = {}; touches = 0; options.hide(); }
      arm(timeout);
    }
    function check() {
      timer = null;
      if (destroyed || active) return;
      if (document.hidden || document.webkitHidden) return;
      if ((options.enabled && !options.enabled()) || busy()) { last = Date.now(); arm(1000); return; }
      var remaining = timeout - (Date.now() - last);
      if (remaining <= 0) show(); else arm(remaining);
    }
    function input(event) {
      if (destroyed || event.isTrusted === false) return;
      if (active && options.ignore && options.ignore(event)) return;
      var type = event.type, id = event.pointerId === undefined ? 'mouse' : String(event.pointerId);
      if (type === 'pointerdown' || type === 'mousedown') held[id] = true;
      else if (type === 'pointerup' || type === 'pointercancel' || type === 'mouseup') delete held[id];
      else if (type.indexOf('touch') === 0) touches = event.touches ? event.touches.length : 0;
      else if (type === 'keydown') keys[event.code || event.key || event.keyCode] = true;
      else if (type === 'keyup') delete keys[event.code || event.key || event.keyCode];
      var wasActive = active;
      last = Date.now();
      if (active) wake();
      else if (timer === null) arm(timeout);
      // The first input wakes the panel without pressing a control underneath it.
      if (wasActive && type !== 'scroll') {
        if (event.cancelable) event.preventDefault();
        event.stopImmediatePropagation();
      }
    }
    function resume() { if (!document.hidden && !document.webkitHidden) check(); }
    function blur() { held = {}; keys = {}; touches = 0; }
    events.forEach(function (name) { document.addEventListener(name, input, true); });
    document.addEventListener('visibilitychange', resume, false);
    document.addEventListener('webkitvisibilitychange', resume, false);
    global.addEventListener('pageshow', resume, false);
    global.addEventListener('blur', blur, false);
    arm(timeout);
    return {
      show: show, wake: wake, isActive: function () { return active; },
      destroy: function () {
        destroyed = true; clearTimeout(timer);
        events.forEach(function (name) { document.removeEventListener(name, input, true); });
        document.removeEventListener('visibilitychange', resume, false);
        document.removeEventListener('webkitvisibilitychange', resume, false);
        global.removeEventListener('pageshow', resume, false); global.removeEventListener('blur', blur, false);
      }
    };
  }
  global.DeckPanelIdle = { create: create };
})(window);
