# Google Календарь голосом
# Плагин для голосового помощника Ирина (Irene Voice Assistant). Нужен файл zgcal.py рядом (папка plugins) и разовое подключение:
#   python zgcal.py setup        (см. docs/VOICE.md, раздел про календарь)
#
# Примеры:
#   «что у меня сегодня», «что у меня завтра», «что на неделе», «когда следующая встреча»
#   «запиши в календарь завтра в десять встреча с Петей»
# А ещё помощник сам предупреждает за remindMinutes минут до начала события.

import os
import sys
import threading
import time
from datetime import datetime, timedelta

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import zgcal  # noqa: E402

try:
    import zdp  # noqa: E402                              # предупреждение на планшете
except ImportError:
    zdp = None

try:
    from plugin_zplanner import parse_when, when_to_speech  # noqa: E402
except ImportError:                                       # плагин планировщика не установлен: запись событий недоступна
    parse_when = None
    when_to_speech = None

modname = "plugin_zcalendar"

calendar = None
_core = None
_options = {}
_thread = None


def start(core):
    return {
        "name": "Google Календарь",
        "version": "1.0",
        "require_online": True,
        "description": """
Чтение и запись событий Google Календаря голосом, предупреждение перед событием.
Примеры: что у меня сегодня; что у меня завтра; что на неделе; когда следующая встреча;
запиши в календарь завтра в десять встреча с Петей.
Подключение: python zgcal.py setup (один раз).
""",
        "default_options": {
            "clientFile": "google_client_secret.json",
            "tokenFile": "google_token.json",
            "calendarId": "primary",
            "remindMinutes": 10,          # предупреждать за столько минут до события (0 — не предупреждать)
            "eventMinutes": 60,           # длительность записываемого события
        },
        "commands": {
            "что у меня сегодня|что на сегодня|что сегодня в календаре|какие встречи сегодня": (cmd_agenda, "today"),
            "что у меня завтра|что на завтра|что завтра в календаре|какие встречи завтра": (cmd_agenda, "tomorrow"),
            "что у меня на неделе|что на неделе|что на этой неделе|какие встречи на неделе": (cmd_agenda, "week"),
            "когда следующая встреча|что дальше в календаре|следующее событие": (cmd_agenda, "next"),
            "запиши в календарь|добавь в календарь|добавь событие|создай событие": cmd_add,
        },
    }


def start_with_options(core, manifest):
    global calendar, _core, _options, _thread
    _core = core
    _options = manifest["options"]
    here = os.path.dirname(os.path.abspath(__file__))
    folder = os.path.abspath(os.path.join(here, ".."))          # файлы ключей лежат в папке Ирины, рядом с planner.json
    calendar = zgcal.GoogleCalendar(os.path.join(folder, _options["clientFile"]), os.path.join(folder, _options["tokenFile"]))
    if _thread is None and int(_options.get("remindMinutes", 0)) > 0:
        _thread = threading.Thread(target=_reminder_loop, daemon=True, name="calendar-reminder")
        _thread.start()


def _say(text):
    print("Календарь:", text)
    if _core is not None:
        _core.play_voice_assistant_speech(text)


def day_range(scope, now):
    """Границы выборки для «сегодня», «завтра», «неделя» и «ближайшее»."""
    midnight = now.replace(hour=0, minute=0, second=0, microsecond=0)
    if scope == "tomorrow":
        return midnight + timedelta(days=1), midnight + timedelta(days=2)
    if scope == "week":
        return now, midnight + timedelta(days=7)
    if scope == "next":
        return now, now + timedelta(days=30)
    return now, midnight + timedelta(days=1)      # «сегодня»: только то, что ещё впереди


def cmd_agenda(core, phrase, scope="today"):
    try:
        now = datetime.now()
        start, end = day_range(scope, now)
        events = calendar.events(start, end, _options["calendarId"], limit=25)
        if scope == "next":
            events = events[:1]
            _say("Следующее: %s %s" % (_day_phrase(events[0], now), events[0]["summary"]) if events else "Ближайших событий нет")
            return
        _say(zgcal.events_to_speech(events, now, scope))
    except zgcal.CalendarError as error:
        _say(str(error))
    except OSError:
        _say("Нет связи с Google Календарём")


def _day_phrase(event, now):
    if event["all_day"]:
        return zgcal._day_name(event["start"], now) + " весь день"
    clock = "в %d %s" % (event["start"].hour, zgcal._plural(event["start"].hour, "час", "часа", "часов"))
    if event["start"].minute:
        clock += " %d %s" % (event["start"].minute, zgcal._plural(event["start"].minute, "минуту", "минуты", "минут"))
    return zgcal._day_name(event["start"], now) + " " + clock


def cmd_add(core, phrase):
    if parse_when is None:
        _say("Для записи событий нужен плагин планировщика")
        return
    parsed = parse_when(phrase)
    if parsed is None or not parsed.text:
        _say("Не понял. Скажите, например: запиши в календарь завтра в десять встреча с Петей")
        return
    now = datetime.now()
    if parsed.due <= now:
        _say("Это время уже прошло")
        return
    try:
        calendar.add_event(parsed.text, parsed.due, int(_options.get("eventMinutes", 60)), _options["calendarId"])
        _say("Записал %s: %s" % (when_to_speech(parsed.due, now), parsed.text))
    except zgcal.CalendarError as error:
        _say(str(error))
    except OSError:
        _say("Нет связи с Google Календарём")


def _reminder_loop():
    """Раз в минуту смотрит ближайшие события и предупреждает один раз за remindMinutes до начала."""
    reminded = set()
    while True:
        try:
            if calendar.is_authorized():
                now = datetime.now()
                lead = timedelta(minutes=int(_options["remindMinutes"]))
                for event in calendar.events(now, now + lead + timedelta(minutes=1), _options["calendarId"], limit=10):
                    if event["all_day"]:
                        continue
                    key = (event["id"], event["start"].isoformat())
                    left = event["start"] - now
                    if key in reminded or left > lead or left < timedelta(0):
                        continue
                    reminded.add(key)
                    minutes = max(1, round(left.total_seconds() / 60))
                    if zdp is not None and _core is not None:
                        zdp.alert(_core, "Скоро событие", "Через %d мин: %s" % (minutes, event["summary"]), "warning")
                    _say("Через %d %s: %s" % (minutes, zgcal._plural(minutes, "минуту", "минуты", "минут"), event["summary"]))
                if len(reminded) > 500:
                    reminded.clear()
        except (zgcal.CalendarError, OSError, ValueError) as error:
            print("Календарь: напоминания временно недоступны:", error)
        time.sleep(60)
