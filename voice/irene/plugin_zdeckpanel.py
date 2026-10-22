# Управление DeckPanel голосом
# Плагин для голосового помощника Ирина (Irene Voice Assistant).
# Распознанная команда отправляется агенту DeckPanel, агент выполняет её и возвращает короткий ответ, который Ирина произносит.
# Имя файла начинается с «plugin_z», чтобы плагин загружался после plugin_mediacmds и его команды «тише», «громче» и «выключи звук»
# управляли DeckPanel. Если нужны прежние медиакоманды, отключите plugin_mediacmds или переименуйте команды ниже.

import json
import urllib.request
import urllib.error

from vacore import VACore

modname = "plugin_zdeckpanel"

# Слова-команды. Ирина отбрасывает слово команды из фразы, поэтому оно передаётся отдельно, а агент получает фразу целиком.
PREFIXES = [
    "громкость", "громче", "тише", "чуть громче", "чуть тише", "сильно громче", "сильно тише",
    "выключи звук", "включи звук", "выключи весь звук", "включи весь звук", "выключи микрофон", "включи микрофон",
    "режим экранов", "режим", "запри мышь", "отпусти мышь", "чёрный экран", "верни экран",
    "следующая страница", "предыдущая страница", "следующий профиль", "предыдущий профиль",
    "микс на зрителей", "микс на себя", "курсор на следующий экран",
    "пауза", "поставь на паузу", "поставь паузу", "продолжи", "продолжай", "сними с паузы", "возобнови", "останови музыку", "останови видео",
    "следующий трек", "следующая песня", "предыдущий трек", "предыдущая песня", "пропусти трек",
    "какая погода", "погода", "что на улице", "сколько градусов на улице", "какая температура на улице",
    "температура процессора", "какая температура процессора", "температура видеокарты", "какая температура видеокарты",
    "загрузка процессора", "загрузка видеокарты", "сколько памяти", "сколько свободно памяти", "какая скорость интернета", "скорость интернета",
    "сколько места на диске", "начни стрим", "запусти стрим", "останови стрим", "начни запись", "запусти запись", "останови запись",
    "отключи уведомление", "сними уведомление", "убери уведомление", "выключи уведомление", "отключи предупреждение", "я прочитал", "я увидел", "хватит напоминать",
    "переключи на сцену", "включи сцену", "микрофон стрим", "микрофон звонок", "микрофон подкаст", "набор микрофона",
]


def start(core: VACore):
    manifest = {
        "name": "DeckPanel",
        "version": "1.0",
        "require_online": False,
        "description": """
Голосовое управление DeckPanel (микшер, экраны, страницы).
Примеры: громкость игры тридцать, тише, чуть громче музыку, выключи микрофон, включи весь звук,
режим экранов расширение, запри мышь, следующая страница, микс на зрителей.
Нужен токен устройства: получите его скриптом pair.py (см. README).
""",
        "options_label": {
            "host": "адрес агента DeckPanel (хост:порт)",
            "token": "токен устройства (получить через pair.py)",
            "speak": "озвучивать ответ (true или false)",
        },
        "default_options": {
            "host": "127.0.0.1:4780",
            "token": "",
            "speak": True,
        },
        "commands": {prefix: (send_phrase, prefix) for prefix in PREFIXES},
    }
    return manifest


def start_with_options(core: VACore, manifest: dict):
    pass


def send_phrase(core: VACore, phrase: str, prefix: str):
    options = core.plugin_options(modname)
    full = (prefix + " " + phrase).strip()
    token = options.get("token", "")
    if not token:
        reply(core, options, "Нет токена DeckPanel. Запустите pair точка пи вай.")
        return

    request = urllib.request.Request(
        "http://%s/api/voice" % options.get("host", "127.0.0.1:4780"),
        data=json.dumps({"phrase": full}).encode("utf-8"),
        headers={"Content-Type": "application/json", "Authorization": "Bearer " + token},
        method="POST",
    )
    try:
        with urllib.request.urlopen(request, timeout=5) as response:
            answer = json.loads(response.read().decode("utf-8"))
        reply(core, options, answer.get("reply", ""))
    except urllib.error.HTTPError as error:
        reply(core, options, "DeckPanel отказал в доступе" if error.code == 401 else "DeckPanel вернул ошибку")
    except Exception:
        reply(core, options, "Не удалось связаться с DeckPanel")


def reply(core: VACore, options: dict, text: str):
    print("DeckPanel:", text)
    if text and options.get("speak", True):
        core.play_voice_assistant_speech(text)
