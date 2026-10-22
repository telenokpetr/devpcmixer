import os
import sys
import tempfile
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, ".."))
import patch_vacore  # noqa: E402
import plugin_zstatus as status  # noqa: E402

SAMPLE = "\n".join([
    "class VACore:",
    "    def play_voice_assistant_speech(self,text_to_speech:str):",
    "        self.lastSay = text_to_speech",
    "    def execute_next(self, command, context):",
    "        try:",
    "            if True:",
    "            # if not founded",
    "            if self.context == None:",
    "                # no context",
    "                self.say(self.plugin_options(\"core\")[\"replyNoCommandFound\"])",
    "    def run_input_str(self):",
    "                        self.execute_next(command_options, None)",
    "                        haveRun = True",
    "                self.execute_next(voice_input_str, self.context)",
    "                haveRun = True",
])


class StatusTests(unittest.TestCase):
    def test_patch_adds_hooks_once(self):
        with tempfile.TemporaryDirectory() as folder:
            path = os.path.join(folder, "vacore.py")
            with open(path, "w", encoding="utf-8") as f:
                f.write(SAMPLE.replace("            if True:\n            # if", "            # if"))
            sys.argv = ["patch_vacore.py", folder]
            self.assertEqual(patch_vacore.main(), 0)
            text = open(path, encoding="utf-8").read()
            self.assertIn("fallback_handler", text)
            self.assertIn("def _emit(", text)
            self.assertEqual(text.count("self._emit(\"heard\""), 2)
            self.assertTrue(os.path.exists(path + ".bak-brain"))
            self.assertEqual(patch_vacore.main(), 0)                    # повтор ничего не ломает
            self.assertEqual(open(path, encoding="utf-8").read(), text)

    def test_events_are_queued_and_blank_text_is_dropped(self):
        while not status._queue.empty():
            status._queue.get_nowait()
        status._enqueue("heard", "  ")
        status._enqueue("said", "Привет")
        self.assertEqual(status._queue.get_nowait(), {"event": "said", "text": "Привет"})
        self.assertTrue(status._queue.empty())

    def test_without_token_nothing_is_sent(self):
        class Core:
            def plugin_options(self, name):
                return {}
        self.assertFalse(status.post(Core(), {"beat": {}}))
        self.assertIn("Помощник", status.info(Core()))


if __name__ == "__main__":
    unittest.main()
