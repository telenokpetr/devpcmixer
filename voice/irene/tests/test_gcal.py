import json
import os
import sys
import tempfile
import unittest
import urllib.parse
from datetime import datetime

sys.path.insert(0, os.path.join(os.path.dirname(__file__), ".."))
import zgcal  # noqa: E402

NOW = datetime(2026, 10, 21, 14, 0, 0)


class FakeHttp:
    def __init__(self):
        self.calls = []
        self.responses = []

    def __call__(self, method, url, headers=None, data=None, timeout=10):
        self.calls.append((method, url, headers or {}, data))
        return self.responses.pop(0)


def make(tmp, http, clock=lambda: 1000.0):
    client = os.path.join(tmp, "client.json")
    with open(client, "w", encoding="utf-8") as f:
        json.dump({"installed": {"client_id": "id123", "client_secret": "sec"}}, f)
    return zgcal.GoogleCalendar(client, os.path.join(tmp, "token.json"), http, clock)


class TokenTests(unittest.TestCase):
    def test_missing_files_give_clear_errors(self):
        with tempfile.TemporaryDirectory() as tmp:
            cal = zgcal.GoogleCalendar(os.path.join(tmp, "no.json"), os.path.join(tmp, "t.json"), FakeHttp())
            with self.assertRaises(zgcal.CalendarError):
                cal._client()
            cal = make(tmp, FakeHttp())
            self.assertFalse(cal.is_authorized())
            with self.assertRaises(zgcal.CalendarError) as ctx:
                cal.events(NOW, NOW)
            self.assertIn("setup", str(ctx.exception))

    def test_auth_url_has_pkce_offline_access_and_calendar_scope(self):
        with tempfile.TemporaryDirectory() as tmp:
            url = make(tmp, FakeHttp()).build_auth_url("http://127.0.0.1:5555", "CHALLENGE", "STATE")
            q = urllib.parse.parse_qs(urllib.parse.urlparse(url).query)
            self.assertEqual(q["client_id"], ["id123"])
            self.assertEqual(q["code_challenge"], ["CHALLENGE"])
            self.assertEqual(q["code_challenge_method"], ["S256"])
            self.assertEqual(q["access_type"], ["offline"])
            self.assertEqual(q["scope"], ["https://www.googleapis.com/auth/calendar.events"])

    def test_expired_token_is_refreshed_and_refresh_token_kept(self):
        with tempfile.TemporaryDirectory() as tmp:
            http = FakeHttp()
            cal = make(tmp, http)
            with open(cal.token_file, "w", encoding="utf-8") as f:
                json.dump({"access_token": "old", "refresh_token": "R", "expires_at": 10}, f)
            http.responses = [(200, {"access_token": "new", "expires_in": 3600}), (200, {"items": []})]
            cal.events(NOW, NOW)
            self.assertEqual(http.calls[0][0], "POST")
            self.assertIn(b"grant_type=refresh_token", http.calls[0][3])
            self.assertEqual(http.calls[1][2]["Authorization"], "Bearer new")
            with open(cal.token_file, encoding="utf-8") as f:
                saved = json.load(f)
            self.assertEqual((saved["access_token"], saved["refresh_token"]), ("new", "R"))

    def test_valid_token_is_not_refreshed(self):
        with tempfile.TemporaryDirectory() as tmp:
            http = FakeHttp()
            cal = make(tmp, http)
            with open(cal.token_file, "w", encoding="utf-8") as f:
                json.dump({"access_token": "ok", "refresh_token": "R", "expires_at": 99999}, f)
            http.responses = [(200, {"items": []})]
            cal.events(NOW, NOW)
            self.assertEqual(len(http.calls), 1)


class EventsTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.http = FakeHttp()
        self.cal = make(self.tmp.name, self.http)
        with open(self.cal.token_file, "w", encoding="utf-8") as f:
            json.dump({"access_token": "ok", "refresh_token": "R", "expires_at": 99999}, f)

    def tearDown(self):
        self.tmp.cleanup()

    def test_events_request_and_parsing(self):
        self.http.responses = [(200, {"items": [
            {"id": "a", "summary": "Планёрка", "start": {"dateTime": "2026-10-21T10:30:00+00:00"}},
            {"id": "b", "summary": "Отпуск", "start": {"date": "2026-10-22"}},
            {"id": "c", "summary": "Отменено", "status": "cancelled", "start": {"dateTime": "2026-10-21T11:00:00+00:00"}},
        ]})]
        events = self.cal.events(NOW, NOW.replace(hour=23))
        url = self.http.calls[0][1]
        q = urllib.parse.parse_qs(urllib.parse.urlparse(url).query)
        self.assertEqual(q["singleEvents"], ["true"])
        self.assertEqual(q["orderBy"], ["startTime"])
        self.assertEqual([e["summary"] for e in events], ["Планёрка", "Отпуск"])      # отменённые отбрасываются
        self.assertTrue(events[1]["all_day"])
        self.assertEqual(events[1]["start"], datetime(2026, 10, 22))

    def test_add_event_sends_start_and_end(self):
        self.http.responses = [(200, {"id": "n", "summary": "Встреча", "start": {"dateTime": "2026-10-22T10:00:00+00:00"}})]
        event = self.cal.add_event("Встреча", datetime(2026, 10, 22, 10, 0), 90)
        method, url, headers, data = self.http.calls[0]
        body = json.loads(data.decode("utf-8"))
        self.assertEqual(method, "POST")
        self.assertEqual(body["summary"], "Встреча")
        self.assertIn("T10:00:00", body["start"]["dateTime"])
        self.assertIn("T11:30:00", body["end"]["dateTime"])
        self.assertEqual(event["summary"], "Встреча")

    def test_google_errors_become_readable(self):
        self.http.responses = [(403, {"error": {"message": "Calendar API has not been used"}})]
        with self.assertRaises(zgcal.CalendarError) as ctx:
            self.cal.events(NOW, NOW)
        self.assertIn("Calendar API", str(ctx.exception))
        self.http.responses = [(401, {})]
        with self.assertRaises(zgcal.CalendarError):
            self.cal.events(NOW, NOW)


class SpeechTests(unittest.TestCase):
    def test_agenda_speech(self):
        events = [
            {"id": "1", "summary": "планёрка", "start": datetime(2026, 10, 21, 15, 0), "all_day": False},
            {"id": "2", "summary": "обед", "start": datetime(2026, 10, 21, 16, 30), "all_day": False},
        ]
        self.assertEqual(zgcal.events_to_speech(events, NOW, "today"), "Сегодня 2 события: в 15 часов планёрка; в 16 часов 30 минут обед")
        self.assertEqual(zgcal.events_to_speech([], NOW, "tomorrow"), "Завтра событий нет")

    def test_week_speech_names_the_day(self):
        events = [{"id": "1", "summary": "отчёт", "start": datetime(2026, 10, 23, 12, 0), "all_day": False}]
        self.assertEqual(zgcal.events_to_speech(events, NOW, "week"), "На неделе 1 событие: в пятницу в 12 часов отчёт")

    def test_all_day_event(self):
        events = [{"id": "1", "summary": "день рождения", "start": datetime(2026, 10, 21), "all_day": True}]
        self.assertEqual(zgcal.events_to_speech(events, NOW, "today"), "Сегодня 1 событие: весь день день рождения")


if __name__ == "__main__":
    unittest.main()
