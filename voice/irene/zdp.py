"""Общие вызовы агента DeckPanel для плагинов Ирины: предупреждения и озвучка на планшете.

Адрес и токен берутся из настроек плагина plugin_zdeckpanel (токен выдаёт pair.py). Любой сбой связи молча возвращает None/False:
Ирина не должна падать из-за того, что агент недоступен.
"""
import json
import urllib.error
import urllib.parse
import urllib.request


def _settings(core):
    options = core.plugin_options("plugin_zdeckpanel")
    return options.get("host", "127.0.0.1:4780"), options.get("token", "")


def alert(core, title, text, level="info"):
    """Показывает предупреждение на планшетах. level: info, warning или critical."""
    host, token = _settings(core)
    if not token:
        return False
    try:
        request = urllib.request.Request(
            "http://%s/api/widget/alert" % host,
            data=json.dumps({"title": title, "text": text, "level": level}).encode("utf-8"),
            headers={"Content-Type": "application/json", "Authorization": "Bearer " + token},
            method="POST",
        )
        with urllib.request.urlopen(request, timeout=3) as response:
            return bool(json.loads(response.read().decode("utf-8")).get("ok"))
    except (urllib.error.URLError, OSError, ValueError):
        return False


def speak(core, wav_bytes, text=""):
    """Отправляет WAV на планшеты. Возвращает число планшетов, получивших озвучку, или None, если агент недоступен."""
    host, token = _settings(core)
    if not token:
        return None
    try:
        request = urllib.request.Request(
            "http://%s/api/widget/speak" % host,
            data=wav_bytes,
            headers={"Content-Type": "audio/wav", "Authorization": "Bearer " + token, "X-Text": urllib.parse.quote(text[:300])},
            method="POST",
        )
        with urllib.request.urlopen(request, timeout=8) as response:
            return int(json.loads(response.read().decode("utf-8")).get("delivered", 0))
    except (urllib.error.URLError, OSError, ValueError):
        return None
