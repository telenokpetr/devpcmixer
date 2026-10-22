# Планировщик голосом: напоминания и отложенные команды DeckPanel
# Плагин для голосового помощника Ирина (Irene Voice Assistant).
#
# Примеры:
#   «Ирина, напомни через двадцать минут выпить воду»
#   «напомни завтра в девять тридцать позвонить маме»
#   «напомни каждый день в восемь вечера принять таблетки»
#   «запланируй в двадцать два ноль ноль режим экранов только основной»   (команда DeckPanel в назначенное время)
#   «что запланировано», «отмени напоминания», «отмени последнее напоминание»
#
# Дела хранятся в файле planner.json рядом с настройками и переживают перезапуск Ирины.

import json
import os
import re
import threading
import time
import urllib.error
import urllib.request
from datetime import datetime, timedelta

try:
    import zdp                                         # предупреждение на планшете; без него остаётся только голос
except ImportError:
    zdp = None

modname = "plugin_zplanner"

# ---------------------------------------------------------------- числа и время (чистые функции, проверяются тестами)

UNITS = {
    "ноль": 0, "нуль": 0, "один": 1, "одна": 1, "одну": 1, "два": 2, "две": 2, "три": 3, "четыре": 4, "пять": 5,
    "шесть": 6, "семь": 7, "восемь": 8, "девять": 9, "десять": 10, "одиннадцать": 11, "двенадцать": 12,
    "тринадцать": 13, "четырнадцать": 14, "пятнадцать": 15, "шестнадцать": 16, "семнадцать": 17,
    "восемнадцать": 18, "девятнадцать": 19,
}
TENS = {"двадцать": 20, "тридцать": 30, "сорок": 40, "пятьдесят": 50, "шестьдесят": 60, "семьдесят": 70,
        "восемьдесят": 80, "девяносто": 90}
WEEKDAYS = {"понедельник": 0, "вторник": 1, "среду": 2, "среда": 2, "четверг": 3, "пятницу": 4, "пятница": 4,
            "субботу": 5, "суббота": 5, "воскресенье": 6}
WEEKDAY_NAMES = ["понедельник", "вторник", "среду", "четверг", "пятницу", "субботу", "воскресенье"]


def normalize(text):
    text = (text or "").lower().replace("ё", "е")
    text = re.sub(r"[^\w\s:]", " ", text)
    return re.sub(r"\s+", " ", text).strip()


def take_number(words, i):
    """Число с позиции i: цифры или слова («сорок пять»). Возвращает (значение, сколько слов занято) или None."""
    if i >= len(words):
        return None
    w = words[i]
    if re.fullmatch(r"\d{1,4}", w):
        return int(w), 1
    if w in TENS:
        if i + 1 < len(words) and words[i + 1] in UNITS and 1 <= UNITS[words[i + 1]] <= 9:
            return TENS[w] + UNITS[words[i + 1]], 2
        return TENS[w], 1
    if w in UNITS:
        return UNITS[w], 1
    return None


class Parsed:
    def __init__(self, due, repeat, text):
        self.due = due
        self.repeat = repeat      # "", "daily", "weekdays", "weekly"
        self.text = text

    def __repr__(self):
        return "Parsed(%s, %r, %r)" % (self.due.strftime("%Y-%m-%d %H:%M:%S"), self.repeat, self.text)


def _unit_seconds(word):
    if word.startswith("секунд"):
        return 1
    if word.startswith("минут"):
        return 60
    if word.startswith("час"):
        return 3600
    if word.startswith("дн") or word == "день":
        return 86400
    return None


def parse_when(phrase, now=None):
    """Разбирает «через двадцать минут …», «завтра в девять тридцать …», «каждый день в восемь вечера …».
    Возвращает Parsed или None, если время не найдено. Остаток фразы становится текстом дела."""
    now = now or datetime.now()
    words = normalize(phrase).split(" ")
    words = [w for w in words if w]
    if not words:
        return None

    repeat = ""
    day_offset = None          # None: день не указан
    weekday = None
    hour = minute = None
    delta_seconds = None
    consumed = [False] * len(words)

    def mark(i, n=1):
        for k in range(i, i + n):
            consumed[k] = True

    i = 0
    while i < len(words):
        w = words[i]
        # повтор
        if w == "каждый" and i + 1 < len(words) and words[i + 1] == "день":
            repeat = "daily"; mark(i, 2); i += 2; continue
        if w == "ежедневно":
            repeat = "daily"; mark(i); i += 1; continue
        if w == "по" and i + 1 < len(words) and words[i + 1] in ("будням", "рабочим"):
            repeat = "weekdays"; mark(i, 2); i += 2
            if i < len(words) and words[i] == "дням":
                mark(i); i += 1
            continue
        if w == "каждую" and i + 1 < len(words) and words[i + 1] == "неделю":
            repeat = "weekly"; mark(i, 2); i += 2; continue
        if w in ("каждый", "каждую") and i + 1 < len(words) and words[i + 1] in WEEKDAYS:
            repeat = "weekly"; weekday = WEEKDAYS[words[i + 1]]; mark(i, 2); i += 2; continue
        # день
        if w == "сегодня":
            day_offset = 0; mark(i); i += 1; continue
        if w == "завтра":
            day_offset = 1; mark(i); i += 1; continue
        if w == "послезавтра":
            day_offset = 2; mark(i); i += 1; continue
        if w == "в" and i + 1 < len(words) and words[i + 1] in WEEKDAYS:
            weekday = WEEKDAYS[words[i + 1]]; mark(i, 2); i += 2; continue
        # через N единиц / через полчаса
        if w == "через":
            total = 0
            j = i + 1
            found = False
            while j < len(words):
                if words[j] == "полчаса":
                    total += 1800; found = True; j += 1; continue
                num = take_number(words, j)
                if num is not None and j + num[1] < len(words) and _unit_seconds(words[j + num[1]]):
                    total += num[0] * _unit_seconds(words[j + num[1]])
                    found = True
                    j += num[1] + 1
                    continue
                if words[j] in ("час", "часа", "минуту", "секунду", "день", "дня") and not found:
                    total += _unit_seconds(words[j]); found = True; j += 1; continue
                break
            if found:
                delta_seconds = total
                mark(i, j - i)
                i = j
                continue
        # в HH:MM / в HH [MM] / в восемь тридцать / в восемь вечера
        if w == "в" and i + 1 < len(words):
            m = re.fullmatch(r"(\d{1,2}):(\d{2})", words[i + 1])
            if m:
                hour, minute = int(m.group(1)), int(m.group(2)); n = 2
            else:
                num = take_number(words, i + 1)
                if num is None or num[0] > 24:
                    i += 1; continue
                hour = num[0]; n = 1 + num[1]; minute = 0
                k = i + n
                # слово «часов/часа/час» после часа
                if k < len(words) and words[k] in ("час", "часа", "часов"):
                    n += 1; k += 1
                # минуты: «тридцать», «ноль ноль», «ровно»
                if k < len(words) and words[k] == "ровно":
                    n += 1; k += 1
                elif k < len(words):
                    mnum = take_number(words, k)
                    if mnum is not None and mnum[0] < 60 and not (k + mnum[1] < len(words) and words[k + mnum[1]] in ("час", "часа", "часов")):
                        # «ноль ноль» → 0 минут
                        if words[k] in ("ноль", "нуль") and k + 1 < len(words) and words[k + 1] in ("ноль", "нуль"):
                            minute = 0; n += 2; k += 2
                        else:
                            minute = mnum[0]; n += mnum[1]; k += mnum[1]
                            if k < len(words) and words[k] in ("минут", "минуты", "минуту"):
                                n += 1; k += 1
            mark(i, n)
            i += n
            # часть суток
            if i < len(words) and words[i] in ("утра", "дня", "вечера", "ночи"):
                part = words[i]
                if part in ("вечера", "дня") and hour < 12:
                    hour += 12
                if part == "ночи" and hour == 12:
                    hour = 0
                if part == "утра" and hour == 12:
                    hour = 0
                mark(i); i += 1
            continue
        i += 1

    rest = " ".join(w for k, w in enumerate(words) if not consumed[k])
    rest = re.sub(r"^(что|о том что|о том|про|чтобы)\s+", "", rest).strip()

    if delta_seconds is not None:
        due = now.replace(microsecond=0) + timedelta(seconds=delta_seconds)
        return Parsed(due, repeat, rest)

    if hour is None and day_offset is None and weekday is None and not repeat:
        return None
    if hour is None:
        hour, minute = 9, 0       # день без времени: утром, в 9:00

    base = now.replace(hour=hour % 24, minute=minute or 0, second=0, microsecond=0)
    if weekday is not None:
        ahead = (weekday - now.weekday()) % 7
        due = base + timedelta(days=ahead)
        if due <= now:
            due += timedelta(days=7)
    elif day_offset is not None:
        due = base + timedelta(days=day_offset)
        if due <= now and day_offset == 0:
            return Parsed(due, repeat, rest)     # «сегодня в 8» уже прошло: вызывающий сообщит об этом
    else:
        due = base
        if due <= now:
            due += timedelta(days=1)
    if repeat == "weekdays" and due.weekday() >= 5:
        due += timedelta(days=7 - due.weekday())
    return Parsed(due, repeat, rest)


def next_repeat(due, repeat):
    nxt = due + timedelta(days=1)
    if repeat == "weekly":
        nxt = due + timedelta(days=7)
    elif repeat == "weekdays":
        while nxt.weekday() >= 5:
            nxt += timedelta(days=1)
    return nxt


def when_to_speech(due, now=None):
    now = now or datetime.now()
    days = (due.date() - now.date()).days
    clock = "в %d %s" % (due.hour, _plural(due.hour, "час", "часа", "часов"))
    if due.minute:
        clock += " %d %s" % (due.minute, _plural(due.minute, "минуту", "минуты", "минут"))
    if days == 0:
        return clock
    if days == 1:
        return "завтра " + clock
    if days == 2:
        return "послезавтра " + clock
    return "%d числа %s" % (due.day, clock)


def _plural(n, one, few, many):
    n = abs(n) % 100
    if 11 <= n <= 19:
        return many
    n %= 10
    if n == 1:
        return one
    if 2 <= n <= 4:
        return few
    return many


def delta_to_speech(seconds):
    seconds = int(round(seconds))
    if seconds < 90:
        return "через %d %s" % (seconds, _plural(seconds, "секунду", "секунды", "секунд"))
    minutes = round(seconds / 60)
    if minutes < 90:
        return "через %d %s" % (minutes, _plural(minutes, "минуту", "минуты", "минут"))
    hours = seconds // 3600
    rest = (seconds % 3600) // 60
    text = "через %d %s" % (hours, _plural(hours, "час", "часа", "часов"))
    if rest:
        text += " %d %s" % (rest, _plural(rest, "минуту", "минуты", "минут"))
    return text


# ---------------------------------------------------------------- хранилище

class Store:
    def __init__(self, path):
        self.path = path
        self.lock = threading.Lock()
        self.items = []
        self._load()

    def _load(self):
        try:
            with open(self.path, "r", encoding="utf-8") as f:
                self.items = json.load(f).get("items", [])
        except (OSError, ValueError):
            self.items = []

    def _save(self):
        tmp = self.path + ".tmp"
        with open(tmp, "w", encoding="utf-8") as f:
            json.dump({"items": self.items}, f, ensure_ascii=False, indent=1)
        os.replace(tmp, self.path)

    def add(self, kind, text, due, repeat):
        with self.lock:
            new_id = max([int(time.time() * 1000)] + [x["id"] + 1 for x in self.items])      # уникален даже при двух делах за одну миллисекунду
            item = {"id": new_id, "kind": kind, "text": text, "due": due.isoformat(timespec="seconds"), "repeat": repeat}
            self.items.append(item)
            self._save()
            return item

    def pop_due(self, now):
        fired = []
        with self.lock:
            keep = []
            for it in self.items:
                due = datetime.fromisoformat(it["due"])
                if due > now:
                    keep.append(it)
                    continue
                fired.append((it, now - due))
                if it.get("repeat"):
                    nxt = next_repeat(due, it["repeat"])
                    while nxt <= now:
                        nxt = next_repeat(nxt, it["repeat"])
                    it = dict(it, due=nxt.isoformat(timespec="seconds"))
                    keep.append(it)
            if fired:
                self.items = keep
                self._save()
        return fired

    def clear(self):
        with self.lock:
            count = len(self.items)
            self.items = []
            self._save()
            return count

    def remove_last(self):
        with self.lock:
            if not self.items:
                return None
            item = max(self.items, key=lambda x: x["id"])
            self.items = [x for x in self.items if x["id"] != item["id"]]
            self._save()
            return item

    def upcoming(self):
        with self.lock:
            return sorted(self.items, key=lambda x: x["due"])


# ---------------------------------------------------------------- плагин Ирины

store = None
_thread = None
_core = None


def start(core):
    manifest = {
        "name": "Планировщик",
        "version": "1.0",
        "require_online": False,
        "description": """
Напоминания и отложенные команды DeckPanel голосом.
Примеры: напомни через двадцать минут выпить воду; напомни завтра в девять тридцать позвонить маме;
напомни каждый день в восемь вечера принять таблетки; запланируй в двадцать два ноль ноль режим экранов только основной;
что запланировано; отмени напоминания; отмени последнее напоминание.
""",
        "default_options": {
            "dataFile": "planner.json",
            "repeatTimes": 2,        # сколько раз повторить напоминание
            "lateMinutes": 10,       # пропущенное при выключенной Ирине дело выполняется, если опоздание не больше
        },
        "commands": {
            "напомни|напомнить|поставь напоминание": (cmd_remind, "reminder"),
            "запланируй|запланировать": (cmd_remind, "command"),
            "что запланировано|мои напоминания|что у меня запланировано|какие напоминания|покажи напоминания": cmd_list,
            "когда следующее напоминание|что дальше по плану": cmd_next,
            "отмени напоминания|удали напоминания|очисти планировщик|отмени все напоминания": cmd_clear,
            "отмени последнее напоминание|удали последнее напоминание": cmd_remove_last,
        },
    }
    return manifest


def start_with_options(core, manifest):
    global store, _thread, _core
    options = manifest["options"]
    _core = core
    store = Store(options["dataFile"])
    if _thread is None:
        _thread = threading.Thread(target=_loop, args=(options,), daemon=True, name="planner")
        _thread.start()


def _say(text):
    print("Планировщик:", text)
    if _core is not None:
        _core.play_voice_assistant_speech(text)


def cmd_remind(core, phrase, kind="reminder"):
    parsed = parse_when(phrase)
    if parsed is None:
        _say("Не понял когда. Скажите, например: напомни через двадцать минут выпить воду")
        return
    if not parsed.text:
        _say("Не понял, о чём напомнить" if kind == "reminder" else "Не понял, что выполнить")
        return
    now = datetime.now()
    if parsed.due <= now:
        _say("Это время уже прошло")
        return
    store.add(kind, parsed.text, parsed.due, parsed.repeat)
    if re.search(r"\bчерез\b", normalize(phrase)) and not parsed.repeat:
        when = delta_to_speech((parsed.due - now).total_seconds())
    else:
        when = when_to_speech(parsed.due, now)
    repeat = {"daily": ", и так каждый день", "weekdays": ", и так по будням", "weekly": ", и так каждую неделю"}.get(parsed.repeat, "")
    if kind == "reminder":
        _say("Хорошо, напомню %s: %s%s" % (when, parsed.text, repeat))
    else:
        _say("Хорошо, %s выполню: %s%s" % (when, parsed.text, repeat))


def cmd_list(core, phrase):
    items = store.upcoming()
    if not items:
        _say("Ничего не запланировано")
        return
    now = datetime.now()
    parts = []
    for it in items[:5]:
        due = datetime.fromisoformat(it["due"])
        parts.append("%s %s" % (when_to_speech(due, now), it["text"]))
    more = "" if len(items) <= 5 else ". И ещё %d" % (len(items) - 5)
    _say("Запланировано %d: %s%s" % (len(items), "; ".join(parts), more))


def cmd_next(core, phrase):
    items = store.upcoming()
    if not items:
        _say("Ничего не запланировано")
        return
    it = items[0]
    _say("Следующее %s: %s" % (when_to_speech(datetime.fromisoformat(it["due"])), it["text"]))


def cmd_clear(core, phrase):
    count = store.clear()
    _say("Удалил %d" % count if count else "Нечего удалять")


def cmd_remove_last(core, phrase):
    item = store.remove_last()
    _say("Отменил: %s" % item["text"] if item else "Нечего отменять")


def _loop(options):
    late = timedelta(minutes=options.get("lateMinutes", 10))
    while True:
        try:
            for item, delay in store.pop_due(datetime.now()):
                if delay > late:
                    continue                      # слишком давно: не будим среди ночи
                _fire(item, options)
        except Exception as error:               # планировщик не должен падать из-за одного дела
            print("Планировщик: ошибка", error)
        time.sleep(2)


def _fire(item, options):
    if item["kind"] == "command":
        reply = _send_to_deckpanel(item["text"])
        _say(reply or "Не удалось выполнить: " + item["text"])
        return
    if zdp is not None and _core is not None:
        zdp.alert(_core, "Напоминание", item["text"], "warning")
    for _ in range(max(1, int(options.get("repeatTimes", 2)))):
        _say("Напоминаю: " + item["text"])
        time.sleep(1)


def _send_to_deckpanel(phrase):
    """Отложенная команда выполняется так же, как голосовая: через агент DeckPanel (настройки берутся у плагина plugin_zdeckpanel)."""
    try:
        options = _core.plugin_options("plugin_zdeckpanel")
        token = options.get("token", "")
        if not token:
            return "Нет токена DeckPanel"
        request = urllib.request.Request(
            "http://%s/api/voice" % options.get("host", "127.0.0.1:4780"),
            data=json.dumps({"phrase": phrase}).encode("utf-8"),
            headers={"Content-Type": "application/json", "Authorization": "Bearer " + token},
            method="POST",
        )
        with urllib.request.urlopen(request, timeout=5) as response:
            return json.loads(response.read().decode("utf-8")).get("reply", "")
    except (urllib.error.URLError, OSError, ValueError):
        return ""
