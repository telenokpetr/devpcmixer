# «Мозг» Фродо: свободная речь через Claude (Anthropic API)
# Плагин для голосового помощника Ирина (Irene Voice Assistant).
#
# Если фраза не совпала ни с одной командой, она уходит сюда. Claude либо отвечает коротко голосом Фродо, либо переводит фразу
# в обычную команду помощника («потише игру» -> «громкость игры двадцать») и Ирина выполняет её как всегда: планировщик, календарь,
# управление DeckPanel. Ключ: https://console.anthropic.com/settings/keys, вставьте его в options/plugin_zbrain.json (поле apiKey).
#
# Нужна правка vacore.py: при отсутствии команды вызывается core.fallback_handler (см. docs/VOICE.md).

import json
import os
import time
import urllib.error
import urllib.request
from datetime import datetime

modname = os.path.basename(__file__)[:-3]

API_URL = "https://api.anthropic.com/v1/messages"
API_VERSION = "2023-06-01"

SYSTEM = (
    "Ты Фродо Бэггинс, голосовой помощник хозяина компьютера. Отвечай по-русски, коротко (одно-два предложения, без списков, "
    "Markdown и эмодзи), от первого лица в мужском роде, дружелюбно. Сегодня {now}.\n"
    "Если просьба — это действие помощника, вызови инструмент run_command и передай ОДНУ команду точной фразой из списка ниже "
    "(числа словами, как в примерах). Если подходящей команды нет, ответь словами и честно скажи, чего не умеешь. "
    "Не выдумывай результат команд: их выполняет сам помощник и сам озвучивает итог.\n"
    "Команды помощника:\n{commands}"
)

TOOLS = [{
    "name": "run_command",
    "description": "Выполнить команду голосового помощника точной фразой из списка команд (без имени помощника).",
    "input_schema": {
        "type": "object",
        "properties": {"phrase": {"type": "string", "description": "Команда, например: громкость игры двадцать"}},
        "required": ["phrase"],
    },
}]

_history = []                       # последние реплики: [{"role": ..., "content": ...}]
_last_used = 0.0
_busy = False


def start(core):
    return {
        "name": "Мозг Фродо (Claude)",
        "version": "1.0",
        "require_online": True,
        "description": "Свободная речь и перевод нестандартных фраз в команды через Claude. Нужен apiKey Anthropic.",
        "options_label": {
            "apiKey": "API-ключ Anthropic (console.anthropic.com)",
            "model": "Модель Claude",
            "maxTokens": "Максимальная длина ответа",
            "memoryMinutes": "Сколько минут помнить разговор",
        },
        "commands": {
            "поболтаем|поговорим": run_chat,
            "справка": run_reference,
        },
        "default_options": {
            "apiKey": "",
            "model": "claude-haiku-5-5",
            "maxTokens": 300,
            "memoryMinutes": 10,
        },
    }


def start_with_options(core, manifest):
    core.fallback_handler = brain


def _commands_text(core, limit=140):
    """Список команд помощника для подсказки модели: первая форма каждой команды."""
    names = []
    for key in getattr(core, "commands", {}).keys():
        first = str(key).split("|")[0].strip()
        if first and first not in names:
            names.append(first)
    return "\n".join("- " + n for n in names[:limit])


def build_request(core, options, text, now=None):
    """Тело запроса к API: системная подсказка с датой и списком команд, недавняя история и новая реплика."""
    global _history, _last_used
    now = now or datetime.now()
    memory = float(options.get("memoryMinutes", 10)) * 60
    if time.time() - _last_used > memory:
        _history = []
    messages = list(_history) + [{"role": "user", "content": text}]
    return {
        "model": options.get("model", "claude-haiku-5-5"),
        "max_tokens": int(options.get("maxTokens", 300)),
        "system": SYSTEM.format(now=now.strftime("%A, %d.%m.%Y, %H:%M"), commands=_commands_text(core)),
        "messages": messages,
        "tools": TOOLS,
    }


def parse_response(data):
    """Возвращает (текст, [фразы команд]) из ответа API."""
    text = " ".join(b.get("text", "") for b in data.get("content", []) if b.get("type") == "text").strip()
    phrases = [b.get("input", {}).get("phrase", "").strip() for b in data.get("content", []) if b.get("type") == "tool_use"]
    return text, [p for p in phrases if p]


def _remember(user_text, answer):
    global _history, _last_used
    _history += [{"role": "user", "content": user_text}, {"role": "assistant", "content": answer or "Выполнено."}]
    _history = _history[-12:]
    _last_used = time.time()


def _emit(core, kind, text):
    """Событие для страницы статуса DeckPanel (если плагин статуса подключён)."""
    emit = getattr(core, "_emit", None)
    if emit is not None:
        emit(kind, text)


def default_post(api_key, body, timeout=25):
    request = urllib.request.Request(
        API_URL, data=json.dumps(body).encode("utf-8"), method="POST",
        headers={"content-type": "application/json", "x-api-key": api_key, "anthropic-version": API_VERSION},
    )
    with urllib.request.urlopen(request, timeout=timeout) as response:
        return json.loads(response.read().decode("utf-8"))


def run_chat(core, phrase, post=default_post):
    """«Поболтаем»: следующие реплики идут Claude без имени помощника, пока разговор не затихнет (20 секунд)."""
    if not phrase:
        core.play_voice_assistant_speech("Да, давай!")
        core.context_set(_chat_turn, 20)
        return
    _chat_turn(core, phrase, post)


def _chat_turn(core, text, post=default_post):
    brain(core, text, post)
    core.context_set(_chat_turn, 20)


def run_reference(core, phrase, post=default_post):
    """«Справка»: короткий точный ответ на вопрос (раньше это делал Perplexity через VseGPT)."""
    if not phrase:
        core.play_voice_assistant_speech("О чём спросить?")
        core.context_set(run_reference, 20)
        return
    brain(core, "Ответь точно и кратко на вопрос: " + phrase, post)


def brain(core, text, post=default_post):
    """Вызывается помощником, когда фраза не совпала ни с одной командой."""
    global _busy
    options = core.plugin_options(modname)
    if not options.get("apiKey"):
        core.play_voice_assistant_speech("Прости, я не понял. Для свободной речи нужен ключ Клода.")
        return
    if _busy:                                          # команда, которую выполняем сами, не должна вернуться сюда снова
        core.play_voice_assistant_speech("Прости, я не понял")
        return
    try:
        data = post(options["apiKey"], build_request(core, options, text))
    except urllib.error.HTTPError as error:
        print("Мозг Фродо: HTTP", error.code)
        _emit(core, "error", "Claude: HTTP %d%s" % (error.code, " (ключ или баланс)" if error.code in (401, 402, 403, 429) else ""))
        core.play_voice_assistant_speech("Не могу связаться с Клодом. Проверьте ключ и баланс." if error.code in (401, 402, 403, 429) else "Не могу связаться с Клодом.")
        return
    except (urllib.error.URLError, OSError, ValueError) as error:
        print("Мозг Фродо: сбой связи:", type(error).__name__)
        _emit(core, "error", "Claude: нет связи")
        core.play_voice_assistant_speech("Нет связи с Клодом.")
        return
    answer, phrases = parse_response(data)
    _remember(text, answer or ("Выполняю: " + "; ".join(phrases) if phrases else ""))
    if answer:
        core.play_voice_assistant_speech(answer)
    for phrase in phrases[:2]:
        print("Мозг Фродо: команда «%s»" % phrase)
        _emit(core, "command", phrase)
        _busy = True
        try:
            core.execute_next(phrase, None)
        finally:
            _busy = False
