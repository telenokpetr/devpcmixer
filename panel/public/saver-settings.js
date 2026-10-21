/* Device-local screen settings, shared by Lite and the full panel; ES5. */
(function (global) {
  'use strict';
  var key = 'dp.saver.settings';
  function get() {
    var raw = {}; try { raw = JSON.parse(global.localStorage.getItem(key) || '{}') || {}; } catch (e) {}
    return { automatic: raw.automatic !== false, delaySeconds: Math.max(30, Math.min(1800, Number(raw.delaySeconds) || 60)), locked: raw.locked !== false };
  }
  function set(value) {
    var normalized = { automatic: value.automatic !== false, delaySeconds: Math.max(30, Math.min(1800, Number(value.delaySeconds) || 60)), locked: value.locked !== false };
    try { global.localStorage.setItem(key, JSON.stringify(normalized)); } catch (e) {}
    var event = global.document.createEvent('Event'); event.initEvent('deckpanel:saver-settings', false, false); global.dispatchEvent(event);
    return normalized;
  }
  global.DeckPanelSaverSettings = { get: get, set: set };
})(window);
