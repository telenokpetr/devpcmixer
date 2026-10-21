import os
import sys
import tempfile
import unittest
from datetime import datetime

sys.path.insert(0, os.path.join(os.path.dirname(__file__), ".."))
import plugin_zplanner as p  # noqa: E402

NOW = datetime(2026, 10, 21, 14, 0, 0)   # среда


class ParseWhenTests(unittest.TestCase):
    def test_relative_minutes_words_and_digits(self):
        r = p.parse_when("через двадцать минут выпить воду", NOW)
        self.assertEqual(r.due, datetime(2026, 10, 21, 14, 20, 0))
        self.assertEqual(r.text, "выпить воду")
        self.assertEqual(p.parse_when("через 5 минут позвонить", NOW).due, datetime(2026, 10, 21, 14, 5, 0))

    def test_relative_compound_and_half_hour(self):
        self.assertEqual(p.parse_when("через два часа тридцать минут встреча", NOW).due, datetime(2026, 10, 21, 16, 30, 0))
        self.assertEqual(p.parse_when("через полчаса чай", NOW).due, datetime(2026, 10, 21, 14, 30, 0))
        self.assertEqual(p.parse_when("через час позвонить", NOW).due, datetime(2026, 10, 21, 15, 0, 0))
        self.assertEqual(p.parse_when("через сорок пять секунд проверить", NOW).due, datetime(2026, 10, 21, 14, 0, 45))

    def test_clock_time_forms(self):
        self.assertEqual(p.parse_when("в 18:30 купить хлеб", NOW).due, datetime(2026, 10, 21, 18, 30))
        self.assertEqual(p.parse_when("в восемнадцать тридцать купить хлеб", NOW).due, datetime(2026, 10, 21, 18, 30))
        self.assertEqual(p.parse_when("в шесть вечера купить хлеб", NOW).due, datetime(2026, 10, 21, 18, 0))
        self.assertEqual(p.parse_when("в семь часов тридцать минут утра зарядка", NOW).due, datetime(2026, 10, 22, 7, 30))   # 7:30 уже прошло: завтра
        self.assertEqual(p.parse_when("в двадцать два ноль ноль выключить", NOW).due, datetime(2026, 10, 21, 22, 0))

    def test_day_words(self):
        self.assertEqual(p.parse_when("завтра в девять тридцать позвонить маме", NOW).due, datetime(2026, 10, 22, 9, 30))
        self.assertEqual(p.parse_when("послезавтра в десять встреча", NOW).due, datetime(2026, 10, 23, 10, 0))
        self.assertEqual(p.parse_when("завтра сдать отчёт", NOW).due, datetime(2026, 10, 22, 9, 0))      # без времени: девять утра
        self.assertEqual(p.parse_when("в пятницу в двенадцать обед", NOW).due, datetime(2026, 10, 23, 12, 0))

    def test_repeat(self):
        r = p.parse_when("каждый день в восемь вечера принять таблетки", NOW)
        self.assertEqual((r.repeat, r.due, r.text), ("daily", datetime(2026, 10, 21, 20, 0), "принять таблетки"))
        r = p.parse_when("по будням в девять планёрка", NOW)
        self.assertEqual((r.repeat, r.due.hour), ("weekdays", 9))
        r = p.parse_when("каждый понедельник в десять отчёт", NOW)
        self.assertEqual((r.repeat, r.due), ("weekly", datetime(2026, 10, 26, 10, 0)))

    def test_no_time_is_not_a_reminder(self):
        self.assertIsNone(p.parse_when("позвонить маме", NOW))
        self.assertIsNone(p.parse_when("", NOW))

    def test_leading_filler_words_are_dropped_from_the_text(self):
        self.assertEqual(p.parse_when("через десять минут что нужно выйти", NOW).text, "нужно выйти")
        self.assertEqual(p.parse_when("через десять минут про встречу", NOW).text, "встречу")


class SpeechTests(unittest.TestCase):
    def test_delta_and_clock_speech(self):
        self.assertEqual(p.delta_to_speech(20 * 60), "через 20 минут")
        self.assertEqual(p.delta_to_speech(60), "через 60 секунд")
        self.assertEqual(p.delta_to_speech(3 * 3600 + 21 * 60), "через 3 часа 21 минуту")
        self.assertEqual(p.when_to_speech(datetime(2026, 10, 22, 9, 30), NOW), "завтра в 9 часов 30 минут")
        self.assertEqual(p.when_to_speech(datetime(2026, 10, 21, 18, 0), NOW), "в 18 часов")


class StoreTests(unittest.TestCase):
    def test_fire_repeat_and_persist(self):
        with tempfile.TemporaryDirectory() as folder:
            path = os.path.join(folder, "planner.json")
            store = p.Store(path)
            store.add("reminder", "чай", datetime(2026, 10, 21, 14, 5), "")
            store.add("reminder", "таблетки", datetime(2026, 10, 21, 14, 10), "daily")
            store.add("reminder", "позже", datetime(2026, 10, 21, 18, 0), "")

            self.assertEqual(store.pop_due(datetime(2026, 10, 21, 14, 1)), [])
            fired = [it["text"] for it, _ in store.pop_due(datetime(2026, 10, 21, 14, 11))]
            self.assertEqual(fired, ["чай", "таблетки"])
            texts = {it["text"]: it["due"] for it in store.upcoming()}
            self.assertNotIn("чай", texts)                                     # разовое удалено
            self.assertEqual(texts["таблетки"], "2026-10-22T14:10:00")        # повторяющееся перенесено на завтра

            again = p.Store(path)                                              # переживает перезапуск
            self.assertEqual(len(again.upcoming()), 2)

    def test_clear_and_remove_last(self):
        with tempfile.TemporaryDirectory() as folder:
            store = p.Store(os.path.join(folder, "planner.json"))
            store.add("reminder", "один", datetime(2026, 10, 22, 9, 0), "")
            second = store.add("reminder", "два", datetime(2026, 10, 22, 10, 0), "")
            self.assertEqual(store.remove_last()["id"], second["id"])
            self.assertEqual(store.clear(), 1)
            self.assertIsNone(store.remove_last())

    def test_items_added_in_the_same_millisecond_get_distinct_ids(self):
        with tempfile.TemporaryDirectory() as folder:
            store = p.Store(os.path.join(folder, "planner.json"))
            ids = {store.add("reminder", str(i), datetime(2026, 10, 22, 9, 0), "")["id"] for i in range(20)}
            self.assertEqual(len(ids), 20)
            store.remove_last()
            self.assertEqual(len(store.upcoming()), 19)

    def test_weekdays_repeat_skips_the_weekend(self):
        self.assertEqual(p.next_repeat(datetime(2026, 10, 23, 9, 0), "weekdays"), datetime(2026, 10, 26, 9, 0))


if __name__ == "__main__":
    unittest.main()
