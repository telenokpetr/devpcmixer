"""Минимальный клиент Google Calendar на стандартной библиотеке (без pip).

Вход по OAuth «Установленное приложение» с PKCE: откроется браузер, вы разрешаете доступ к календарю, токен сохраняется
в файл. Дальше работают чтение и добавление событий. Настройка один раз:  python zgcal.py setup
"""
import base64
import hashlib
import http.server
import json
import os
import secrets
import socket
import sys
import threading
import time
import urllib.error
import urllib.parse
import urllib.request
import webbrowser
from datetime import datetime, timedelta

AUTH_URL = "https://accounts.google.com/o/oauth2/v2/auth"
TOKEN_URL = "https://oauth2.googleapis.com/token"
API = "https://www.googleapis.com/calendar/v3"
SCOPE = "https://www.googleapis.com/auth/calendar.events"


class CalendarError(Exception):
    pass


def default_http(method, url, headers=None, data=None, timeout=10):
    """Возвращает (код, словарь из JSON). Ошибки HTTP возвращаются кодом, а не исключением."""
    request = urllib.request.Request(url, data=data, headers=headers or {}, method=method)
    try:
        with urllib.request.urlopen(request, timeout=timeout) as response:
            body = response.read().decode("utf-8")
            return response.status, json.loads(body) if body else {}
    except urllib.error.HTTPError as error:
        try:
            return error.code, json.loads(error.read().decode("utf-8"))
        except ValueError:
            return error.code, {}


def _pkce():
    verifier = base64.urlsafe_b64encode(secrets.token_bytes(48)).rstrip(b"=").decode("ascii")
    challenge = base64.urlsafe_b64encode(hashlib.sha256(verifier.encode("ascii")).digest()).rstrip(b"=").decode("ascii")
    return verifier, challenge


class GoogleCalendar:
    def __init__(self, client_file, token_file, http=default_http, clock=time.time):
        self.client_file = client_file
        self.token_file = token_file
        self._http = http
        self._clock = clock

    # ------------------------------------------------------------ вход и токены

    def _client(self):
        try:
            with open(self.client_file, "r", encoding="utf-8") as f:
                data = json.load(f)
        except (OSError, ValueError):
            raise CalendarError("Нет файла %s с данными приложения Google" % self.client_file)
        client = data.get("installed") or data.get("web")
        if not client or "client_id" not in client:
            raise CalendarError("В файле %s нет client_id" % self.client_file)
        return client

    def is_authorized(self):
        return os.path.isfile(self.token_file)

    def build_auth_url(self, redirect_uri, challenge, state):
        query = {
            "client_id": self._client()["client_id"], "redirect_uri": redirect_uri, "response_type": "code", "scope": SCOPE,
            "code_challenge": challenge, "code_challenge_method": "S256", "state": state,
            "access_type": "offline", "prompt": "consent",
        }
        return AUTH_URL + "?" + urllib.parse.urlencode(query)

    def authorize(self, timeout=240, open_browser=True):
        """Один раз: открывает браузер, ждёт ответа Google на локальном адресе, сохраняет токен."""
        client = self._client()
        verifier, challenge = _pkce()
        state = secrets.token_urlsafe(16)
        # Постоянный порт нужен клиентам типа «Веб-приложение»: их адрес перенаправления надо заранее вписать в консоли Google.
        # Для клиента «Приложение для ПК» подойдёт любой порт: если 8765 занят, берём свободный.
        port = 8765
        probe = socket.socket()
        try:
            probe.bind(("127.0.0.1", port))
        except OSError:
            probe.close()
            probe = socket.socket()
            probe.bind(("127.0.0.1", 0))
            port = probe.getsockname()[1]
        probe.close()
        redirect = "http://127.0.0.1:%d" % port
        result = {}

        class Handler(http.server.BaseHTTPRequestHandler):
            def do_GET(self):
                query = urllib.parse.parse_qs(urllib.parse.urlparse(self.path).query)
                result["code"] = (query.get("code") or [None])[0]
                result["state"] = (query.get("state") or [None])[0]
                result["error"] = (query.get("error") or [None])[0]
                self.send_response(200)
                self.send_header("Content-Type", "text/html; charset=utf-8")
                self.end_headers()
                self.wfile.write("<html><body style='font-family:sans-serif'><h2>Готово</h2>Можно закрыть эту вкладку и вернуться в Ирину.</body></html>".encode("utf-8"))

            def log_message(self, *args):
                pass

        server = http.server.HTTPServer(("127.0.0.1", port), Handler)
        server.timeout = timeout
        url = self.build_auth_url(redirect, challenge, state)
        print("Открываю браузер для входа в Google. Если он не открылся, откройте ссылку вручную:\n" + url)
        if open_browser:
            webbrowser.open(url)
        thread = threading.Thread(target=server.handle_request, daemon=True)
        thread.start()
        thread.join(timeout)
        server.server_close()
        if result.get("error"):
            raise CalendarError("Доступ не разрешён: " + result["error"])
        if not result.get("code") or result.get("state") != state:
            raise CalendarError("Google не вернул код подтверждения (истекло время или неверный ответ)")

        body = urllib.parse.urlencode({
            "client_id": client["client_id"], "client_secret": client.get("client_secret", ""), "code": result["code"],
            "code_verifier": verifier, "grant_type": "authorization_code", "redirect_uri": redirect,
        }).encode("ascii")
        status, data = self._http("POST", TOKEN_URL, {"Content-Type": "application/x-www-form-urlencoded"}, body)
        if status != 200 or "access_token" not in data:
            raise CalendarError("Не удалось получить токен: %s" % data.get("error_description", status))
        self._save_token(data)

    def _save_token(self, data, previous=None):
        token = {
            "access_token": data["access_token"],
            "refresh_token": data.get("refresh_token") or (previous or {}).get("refresh_token"),
            "expires_at": self._clock() + int(data.get("expires_in", 3600)) - 60,
        }
        tmp = self.token_file + ".tmp"
        with open(tmp, "w", encoding="utf-8") as f:
            json.dump(token, f)
        os.replace(tmp, self.token_file)
        return token

    def _access_token(self):
        try:
            with open(self.token_file, "r", encoding="utf-8") as f:
                token = json.load(f)
        except (OSError, ValueError):
            raise CalendarError("Календарь не подключён: выполните  python zgcal.py setup")
        if token.get("expires_at", 0) > self._clock():
            return token["access_token"]
        if not token.get("refresh_token"):
            raise CalendarError("Нет refresh-токена: повторите  python zgcal.py setup")
        client = self._client()
        body = urllib.parse.urlencode({
            "client_id": client["client_id"], "client_secret": client.get("client_secret", ""),
            "refresh_token": token["refresh_token"], "grant_type": "refresh_token",
        }).encode("ascii")
        status, data = self._http("POST", TOKEN_URL, {"Content-Type": "application/x-www-form-urlencoded"}, body)
        if status != 200 or "access_token" not in data:
            raise CalendarError("Не удалось обновить токен: %s" % data.get("error_description", status))
        return self._save_token(data, token)["access_token"]

    # ------------------------------------------------------------ события

    def _call(self, method, path, query=None, body=None):
        url = API + path
        if query:
            url += "?" + urllib.parse.urlencode(query)
        headers = {"Authorization": "Bearer " + self._access_token()}
        data = None
        if body is not None:
            data = json.dumps(body).encode("utf-8")
            headers["Content-Type"] = "application/json"
        status, result = self._http(method, url, headers, data)
        if status == 401:
            raise CalendarError("Google отклонил токен: повторите  python zgcal.py setup")
        if status >= 400:
            raise CalendarError("Ошибка Google Calendar %s: %s" % (status, (result.get("error") or {}).get("message", "")))
        return result

    @staticmethod
    def _rfc3339(moment):
        if moment.tzinfo is None:
            moment = moment.astimezone()
        return moment.isoformat(timespec="seconds")

    def events(self, start, end, calendar_id="primary", limit=25):
        """События между start и end (datetime), по возрастанию времени. Повторяющиеся разворачиваются в отдельные."""
        result = self._call("GET", "/calendars/%s/events" % urllib.parse.quote(calendar_id, safe=""), {
            "timeMin": self._rfc3339(start), "timeMax": self._rfc3339(end), "singleEvents": "true",
            "orderBy": "startTime", "maxResults": limit,
        })
        return [normalize_event(item) for item in result.get("items", []) if item.get("status") != "cancelled"]

    def add_event(self, summary, start, minutes=60, calendar_id="primary"):
        end = start + timedelta(minutes=minutes)
        body = {"summary": summary, "start": {"dateTime": self._rfc3339(start)}, "end": {"dateTime": self._rfc3339(end)}}
        result = self._call("POST", "/calendars/%s/events" % urllib.parse.quote(calendar_id, safe=""), body=body)
        return normalize_event(result)


def normalize_event(item):
    """Событие Google -> {id, summary, start (datetime), all_day}. Даты без часового пояса приводятся к местному времени."""
    start = item.get("start", {})
    if "dateTime" in start:
        moment = datetime.fromisoformat(start["dateTime"].replace("Z", "+00:00")).astimezone().replace(tzinfo=None)
        all_day = False
    else:
        moment = datetime.fromisoformat(start.get("date", "1970-01-01"))
        all_day = True
    return {"id": item.get("id", ""), "summary": item.get("summary") or "без названия", "start": moment, "all_day": all_day}


def _plural(n, one, few, many):
    n = abs(n) % 100
    if 11 <= n <= 19:
        return many
    n %= 10
    return one if n == 1 else few if 2 <= n <= 4 else many


def events_to_speech(events, now, scope):
    """Читаемый ответ: «Сегодня 2 события: в 10 часов планёрка; в 15 часов 30 минут обед»."""
    if not events:
        return {"today": "Сегодня событий нет", "tomorrow": "Завтра событий нет", "week": "На неделе событий нет"}.get(scope, "Событий нет")
    parts = []
    for event in events[:6]:
        day = (event["start"].date() - now.date()).days
        if event["all_day"]:
            when = "весь день" if scope != "week" else _day_name(event["start"], now) + " весь день"
        else:
            clock = "в %d %s" % (event["start"].hour, _plural(event["start"].hour, "час", "часа", "часов"))
            if event["start"].minute:
                clock += " %d %s" % (event["start"].minute, _plural(event["start"].minute, "минуту", "минуты", "минут"))
            when = clock if scope in ("today", "tomorrow") else _day_name(event["start"], now) + " " + clock
        parts.append("%s %s" % (when, event["summary"]))
    n = len(events)
    head = {"today": "Сегодня", "tomorrow": "Завтра", "week": "На неделе"}.get(scope, "Впереди")
    tail = "" if n <= 6 else ". И ещё %d" % (n - 6)
    return "%s %d %s: %s%s" % (head, n, _plural(n, "событие", "события", "событий"), "; ".join(parts), tail)


def _day_name(moment, now):
    days = (moment.date() - now.date()).days
    if days == 0:
        return "сегодня"
    if days == 1:
        return "завтра"
    return ["в понедельник", "во вторник", "в среду", "в четверг", "в пятницу", "в субботу", "в воскресенье"][moment.weekday()]


def main():
    here = os.path.dirname(os.path.abspath(__file__))
    if os.path.basename(here).lower() == "plugins":       # плагин ищет файлы в папке Ирины, на уровень выше plugins
        here = os.path.abspath(os.path.join(here, ".."))
    client = os.path.join(here, "google_client_secret.json")
    token = os.path.join(here, "google_token.json")
    if len(sys.argv) < 2 or sys.argv[1] not in ("setup", "test"):
        print(__doc__)
        return 1
    calendar = GoogleCalendar(client, token)
    if sys.argv[1] == "setup":
        calendar.authorize()
        print("Готово: токен сохранён в", token)
    now = datetime.now()
    for event in calendar.events(now, now + timedelta(days=7), limit=5):
        print(event["start"].strftime("%d.%m %H:%M"), event["summary"])
    return 0


if __name__ == "__main__":
    sys.exit(main())
