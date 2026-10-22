# Статус помощника для DeckPanel: события разговора и «пульс»
# Плагин для голосового помощника Ирина (Irene Voice Assistant). Нужна правка ядра: python patch_vacore.py "<папка Ирины>".
#
# Передаёт агенту, что услышала Ирина, что ответила, какие команды выполнила и об ошибках; раз в 15 секунд сообщает,
# что она на связи. Страница «Голосовой помощник» в настройках DeckPanel (панель и Lite) показывает это без консольного окна.
# Нужен токен устройства (pair-deckpanel.py), как для команд. Без него плагин ничего не отправляет.

import json
import os
import queue
import sys
import threading
import time
import urllib.error
import urllib.request

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

modname = os.path.basename(__file__)[:-3]
_queue = queue.Queue(maxsize=200)
_started = False


def start(core):
    return {
        "name": "Статус для DeckPanel",
        "version": "1.0",
        "require_online": False,
        "description": "Отправляет в DeckPanel события разговора и состояние помощника.",
        "default_options": {"pulseSeconds": 15},
    }


def start_with_options(core, manifest):
    global _started
    core.event_hook = lambda kind, text: _enqueue(kind, text)
    if not _started:
        _started = True
        threading.Thread(target=_worker, args=(core,), daemon=True, name="deckpanel-status").start()
        threading.Thread(target=_pulse, args=(core, int(manifest["options"].get("pulseSeconds", 15))), daemon=True, name="deckpanel-pulse").start()


def _enqueue(kind, text):
    if not text or not str(text).strip():
        return
    try:
        _queue.put_nowait({"event": kind, "text": str(text)})
    except queue.Full:
        pass


def post(core, body):
    """Отправляет сообщение агенту. Возвращает True при успехе; любые сбои связи молча игнорируются."""
    options = core.plugin_options("plugin_zdeckpanel")
    token = options.get("token", "")
    if not token:
        return False
    try:
        request = urllib.request.Request(
            "http://%s/api/widget/assistant" % options.get("host", "127.0.0.1:4780"),
            data=json.dumps(body).encode("utf-8"),
            headers={"Content-Type": "application/json", "Authorization": "Bearer " + token},
            method="POST",
        )
        with urllib.request.urlopen(request, timeout=3):
            return True
    except (urllib.error.URLError, OSError, ValueError):
        return False


def info(core):
    """Короткое описание состояния для страницы статуса."""
    def option(name, key):
        try:
            return core.plugin_options(name).get(key, "")
        except Exception:
            return ""
    here = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), ".."))
    return {
        "Помощник": "на связи",
        "Свободная речь (Claude)": "ключ задан, модель %s" % (option("plugin_zbrain", "model") or "?") if option("plugin_zbrain", "apiKey") else "нет ключа: options/plugin_zbrain.json",
        "Команды DeckPanel": "подключены" if option("plugin_zdeckpanel", "token") else "нет токена: pair-deckpanel.py",
        "Озвучка": {"ipad": "на планшете", "both": "планшет и ПК", "pc": "только ПК"}.get(option("plugin_playwav_deckpanel", "mode") or "ipad", "на планшете"),
        "Календарь Google": "подключён" if os.path.exists(os.path.join(here, "google_token.json")) else "не подключён",
    }


def _worker(core):
    while True:
        item = _queue.get()
        post(core, item)


def _pulse(core, seconds):
    time.sleep(5)
    while True:
        try:
            post(core, {"beat": info(core)})
        except Exception:
            pass
        time.sleep(max(5, seconds))
