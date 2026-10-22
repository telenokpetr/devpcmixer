import os
import sys
import unittest
from datetime import datetime

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), ".."))
sys.modules.setdefault("vacore", type(sys)("vacore"))
import plugin_zlangtime as lt  # noqa: E402


class FakeCore:
    def __init__(self):
        self.said, self.played, self.n = [], [], 0

    def get_tempfilename(self):
        self.n += 1
        return os.path.join(os.path.dirname(os.path.abspath(__file__)), "tmp_langtime_%d" % self.n)

    def play_wav(self, path):
        self.played.append(os.path.exists(path))

    def play_voice_assistant_speech(self, text):
        self.said.append(text)


class LangTimeTests(unittest.TestCase):
    def test_language_is_found_from_the_rest_of_the_phrase(self):
        self.assertEqual(lt.find_language("английски"), "en")
        self.assertEqual(lt.find_language("по-испански"), "es")
        self.assertEqual(lt.find_language("немецки пожалуйста"), "de")
        self.assertEqual(lt.find_language("французски"), "fr")
        self.assertIsNone(lt.find_language(""))
        self.assertIsNone(lt.find_language("японски"))

    def test_phrases(self):
        self.assertEqual(lt.time_phrase("en", datetime(2026, 1, 1, 15, 5)), "The time is 3:05 PM.")
        self.assertEqual(lt.time_phrase("en", datetime(2026, 1, 1, 0, 30)), "The time is 12:30 AM.")
        self.assertEqual(lt.time_phrase("de", datetime(2026, 1, 1, 9, 45)), "Es ist 9 Uhr 45.")

    def test_english_uses_windows_voice_and_plays_the_file(self):
        core = FakeCore()
        made = []
        def sapi(text, voice, path):
            made.append((text, voice)); open(path, "wb").write(b"RIFF")
        if sys.platform == "win32":
            self.assertTrue(lt.speak_in(core, "en", datetime(2026, 1, 1, 15, 5), sapi=sapi))
            self.assertEqual(made, [("The time is 3:05 PM.", "Zira")])
            self.assertEqual(core.played, [True])

    def test_language_without_model_is_reported_not_raised(self):
        core = FakeCore()
        self.assertFalse(lt.speak_in(core, "fr", datetime(2026, 1, 1, 9, 0), silero=lambda *a: self.fail("модели нет")))
        lt.cmd_time(core, "по-французски")
        self.assertEqual(core.said, ["Голос для этого языка не установлен"])
        lt.cmd_time(core, "")
        self.assertIn("На каком языке", core.said[-1])


if __name__ == "__main__":
    unittest.main()
