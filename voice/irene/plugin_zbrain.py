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

# Справочник команд для модели: точные формы, которые понимают агент DeckPanel, планировщик и календарь
GUIDE = """Звук (каналы: игра, чат, музыка, система, микрофон; числа словами или цифрами от 0 до 100):
- громкость игры тридцать | громкость чата сорок пять | громкость музыки двадцать | громкость семьдесят (основной выход)
- тише | громче | тише игру | громче музыку | чуть громче музыку | сильно тише игру | громче музыку на десять | тише игру на пять
- выключи звук | включи звук | выключи микрофон | включи микрофон | выключи звук игры | включи звук игры
- выключи весь звук | включи весь звук
- пауза | продолжи | следующий трек | предыдущий трек
- отключи уведомление (снять жёлтый знак и сигнал напоминания на часах)
Погода и состояние ПК (ответ даёт сам помощник, передавай как есть):
- какая погода | какая температура процессора | температура видеокарты | загрузка процессора | загрузка видеокарты | сколько свободно памяти | какая скорость интернета | сколько места на диске
Мониторы (яркость, контраст, вход, пресеты):
- яркость пятьдесят | яркость основного монитора тридцать | ярче | темнее | чуть ярче | контраст шестьдесят | переключи вход на HDMI | режим ночь | режим кино
OBS и микрофон:
- начни стрим | останови стрим | начни запись | останови запись | переключи на сцену игра | микрофон звонок | микрофон стрим | микрофон подкаст
- микс на зрителей (зрители слышат) | микс на себя (слышу только я, «слушаю сам»)
Страницы и экраны:
- следующая страница | предыдущая страница | следующий профиль | предыдущий профиль
- режим экранов расширение | режим экранов дублирование | режим экранов только основной | режим экранов только второй
- запри мышь | отпусти мышь | чёрный экран | верни экран | курсор на следующий экран
Планировщик (время словами):
- напомни через двадцать минут выпить воду | напомни завтра в восемь утра выгулять собаку | напомни в пятницу в пятнадцать тридцать записаться к врачу | напомни каждый день в восемь вечера принять таблетки
- запланируй в двадцать два ноль ноль режим экранов только основной
- поставь будильник на семь тридцать | поставь будильник каждый день в семь | выключи будильник | отложи будильник | отмени будильники
- что запланировано | какие будильники | отмени напоминания
Календарь:
- что у меня сегодня | что у меня завтра | что у меня на неделе | когда следующая встреча
- запиши в календарь завтра в десять встреча с Петей
Другое:
- скажи время по английски (также по испански, по немецки, по французски)
- справка <вопрос> (точный короткий ответ на вопрос)"""

SYSTEM = (
    "Ты Фродо Бэггинс, голосовой помощник хозяина компьютера. Отвечай по-русски, коротко (одно-два предложения, без списков, "
    "Markdown и эмодзи), от первого лица в мужском роде, дружелюбно. Сегодня {now}.\n"
    "Если просьба — это действие помощника, вызови инструмент run_command и передай ОДНУ команду точной фразой из списка ниже "
    "(числа словами, как в примерах). Если подходящей команды нет, ответь словами и честно скажи, чего не умеешь. "
    "Не выдумывай результат команд: их выполняет сам помощник и сам озвучивает итог.\n"
    "Справочник команд (передавай точную форму, подставляя нужные числа и слова):\n{guide}\n"
    "Другие команды установленных плагинов:\n{commands}\n"
    "Правила:\n"
    "1. Любую просьбу изменить звук, экран, страницу, напоминание или календарь выполняй вызовом run_command, а не словами.\n"
    "2. «тише» и «громче» по умолчанию без добавок; «чуть» — для «немного», «слегка»; «сильно» — только для «намного», «гораздо», «очень».\n"
    "3. Не добавляй в команду то, чего хозяин не говорил: минуты, числа, каналы. Время и числа передавай словами хозяина.\n"
    "4. Фактические вопросы («что такое…», «какая столица…») можно передать командой «справка <вопрос>». Шутки, советы, мнения, творчество и болтовню отвечай сам, коротко.\n"
    "5. Жалоба на звук («музыка слишком громкая», «в чате почти не слышно», «слишком тихо») — это просьба: вызови команду громкости, а не комментируй. "
    "Фразы «разбуди меня в семь», «через полчаса выключить духовку» превращай в напоминание: «напомни завтра в семь утра проснуться», «напомни через тридцать минут выключить духовку» (полчаса = тридцать минут).\n"
    "Просьбы вроде «тут шумно», «слишком громко», «ничего не слышно» тоже переводи в подходящую команду громкости. "
    "Если непонятно, о каком канале речь, выбирай основной выход. Если фраза похожа на команду, но искажена распознаванием речи, "
    "восстанови смысл.{memory}"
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
            "запомни|запомните": cmd_remember,
            "что ты помнишь|что ты запомнил|что ты знаешь обо мне": cmd_recall,
            "забудь всё|забудь все|забудь всё что я просил": cmd_forget,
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


MEMORY_FILE = "brain_memory.json"
MAX_FACTS = 30


def _memory_path():
    return os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", MEMORY_FILE))


def load_memory(path=None):
    try:
        with open(path or _memory_path(), encoding="utf-8") as f:
            data = json.load(f)
        return [str(x)[:200] for x in data.get("facts", [])][:MAX_FACTS]
    except (OSError, ValueError, AttributeError):
        return []


def save_memory(facts, path=None):
    with open(path or _memory_path(), "w", encoding="utf-8") as f:
        json.dump({"facts": facts[-MAX_FACTS:]}, f, ensure_ascii=False, indent=1)


def memory_text(facts):
    """Блок подсказки с тем, что хозяин просил запомнить (имена, привычки, свои слова для команд)."""
    if not facts:
        return ""
    return "\nТо, что просил запомнить хозяин (учитывай, в том числе его собственные названия команд):\n" + "\n".join("- " + f for f in facts)


def cmd_remember(core, phrase):
    phrase = (phrase or "").strip()
    if not phrase:
        core.play_voice_assistant_speech("Что запомнить?")
        return
    facts = load_memory()
    facts.append(phrase)
    save_memory(facts)
    core.play_voice_assistant_speech("Запомнил")
    _emit(core, "status", "Запомнил: " + phrase)


def cmd_recall(core, phrase):
    facts = load_memory()
    core.play_voice_assistant_speech("Я помню: " + "; ".join(facts[-5:]) if facts else "Пока ничего не просили запомнить")


def cmd_forget(core, phrase):
    save_memory([])
    core.play_voice_assistant_speech("Всё забыл")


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
    messages = [m for m in _history if str(m.get("content", "")).strip()] + [{"role": "user", "content": text}]
    return {
        "model": options.get("model", "claude-haiku-5-5"),
        "max_tokens": int(options.get("maxTokens", 300)),
        "system": SYSTEM.format(now=now.strftime("%A, %d.%m.%Y, %H:%M"), guide=GUIDE, commands=_commands_text(core), memory=memory_text(load_memory())),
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
    if not user_text.strip():
        return
    _history += [{"role": "user", "content": user_text}, {"role": "assistant", "content": answer.strip() or "Хорошо."}]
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
    global _busy, _history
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
        try:
            detail = error.read().decode("utf-8", "replace")[:160].replace(options["apiKey"], "***")
        except Exception:
            detail = ""
        print("Мозг Фродо: HTTP", error.code, detail)
        _emit(core, "error", "Claude: HTTP %d%s %s" % (error.code, " (ключ или баланс)" if error.code in (401, 402, 403, 429) else "", detail))
        if error.code == 400:
            _history = []                              # сбой мог быть из-за испорченной истории: начинаем разговор заново
        core.play_voice_assistant_speech("Не могу связаться с Клодом. Проверьте ключ и баланс." if error.code in (401, 402, 403, 429) else "Не могу связаться с Клодом.")
        return
    except (urllib.error.URLError, OSError, ValueError) as error:
        print("Мозг Фродо: сбой связи:", type(error).__name__)
        _emit(core, "error", "Claude: нет связи")
        core.play_voice_assistant_speech("Нет связи с Клодом.")
        return
    answer, phrases = parse_response(data)
    if not answer and not phrases:
        core.play_voice_assistant_speech("Прости, я не понял")
        return
    _remember(text, answer or "Выполняю: " + "; ".join(phrases))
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
