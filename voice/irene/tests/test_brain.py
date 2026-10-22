import os
import sys
import unittest
import urllib.error
from datetime import datetime

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), ".."))
sys.modules.setdefault("vacore", type(sys)("vacore"))
import plugin_zbrain as brain  # noqa: E402


class FakeCore:
    def __init__(self, options):
        self.options = options
        self.said = []
        self.executed = []
        self.commands = {"громкость игры|громкость игры на": None, "напомни|напомнить": None}
        self.contexts = []

    def plugin_options(self, name):
        return self.options

    def play_voice_assistant_speech(self, text):
        self.said.append(text)

    def context_set(self, context, duration=None):
        self.contexts.append((context, duration))

    def execute_next(self, phrase, context):
        self.executed.append(phrase)


def reply(*blocks):
    return {"content": list(blocks)}


class BrainTests(unittest.TestCase):
    def setUp(self):
        brain._history = []
        brain._last_used = 0.0
        brain._busy = False
        self.core = FakeCore({"apiKey": "k", "model": "claude-haiku-5-5", "maxTokens": 100, "memoryMinutes": 10})

    def test_request_contains_date_commands_and_tool(self):
        body = brain.build_request(self.core, self.core.options, "сколько там", datetime(2026, 10, 22, 9, 30))
        self.assertIn("22.10.2026", body["system"])
        self.assertIn("- громкость игры", body["system"])
        self.assertEqual(body["tools"][0]["name"], "run_command")
        self.assertEqual(body["messages"][-1], {"role": "user", "content": "сколько там"})

    def test_text_answer_is_spoken(self):
        brain.brain(self.core, "как дела", post=lambda key, body: reply({"type": "text", "text": "Хорошо, спасибо."}))
        self.assertEqual(self.core.said, ["Хорошо, спасибо."])
        self.assertEqual(self.core.executed, [])

    def test_tool_call_runs_command_once_without_loop(self):
        def post(key, body):
            return reply({"type": "text", "text": "Сейчас."}, {"type": "tool_use", "id": "t", "name": "run_command", "input": {"phrase": "громкость игры тридцать"}})
        brain.brain(self.core, "потише игру", post=post)
        self.assertEqual(self.core.executed, ["громкость игры тридцать"])
        self.assertEqual(self.core.said, ["Сейчас."])
        self.assertFalse(brain._busy)

    def test_command_that_falls_back_again_does_not_recurse(self):
        brain._busy = True
        brain.brain(self.core, "что-то", post=lambda *a: self.fail("не должно обращаться к API"))
        self.assertEqual(self.core.said, ["Прости, я не понял"])

    def test_missing_key_and_errors_are_spoken_not_raised(self):
        core = FakeCore({"apiKey": ""})
        brain.brain(core, "привет", post=lambda *a: self.fail("без ключа обращаться нельзя"))
        self.assertIn("ключ", core.said[0])

        def denied(key, body):
            raise urllib.error.HTTPError("u", 429, "limit", {}, None)
        brain.brain(self.core, "привет", post=denied)
        self.assertIn("баланс", self.core.said[-1])

        def offline(key, body):
            raise urllib.error.URLError("down")
        brain.brain(self.core, "привет", post=offline)
        self.assertIn("Нет связи", self.core.said[-1])

    def test_chat_and_reference_commands_use_claude(self):
        answers = []
        def post(key, body):
            answers.append(body["messages"][-1]["content"])
            return reply({"type": "text", "text": "Ответ"})
        brain.run_chat(self.core, "", post)
        self.assertEqual(self.core.said, ["Да, давай!"])
        brain.run_chat(self.core, "расскажи шутку", post)
        brain.run_reference(self.core, "высота Эвереста", post)
        self.assertEqual(answers, ["расскажи шутку", "Ответь точно и кратко на вопрос: высота Эвереста"])
        self.assertEqual(len([c for c in self.core.contexts if c[1] == 20]), 2)       # разговор продолжается после каждой реплики

    def test_memory_is_saved_loaded_and_put_into_the_prompt(self):
        import tempfile
        path = os.path.join(tempfile.mkdtemp(), "m.json")
        self.assertEqual(brain.load_memory(path), [])
        brain.save_memory(["врубай стрим значит микс на зрителей"], path)
        facts = brain.load_memory(path)
        self.assertEqual(facts, ["врубай стрим значит микс на зрителей"])
        self.assertIn("врубай стрим", brain.memory_text(facts))
        self.assertEqual(brain.memory_text([]), "")
        brain.save_memory([str(i) for i in range(50)], path)
        self.assertEqual(len(brain.load_memory(path)), brain.MAX_FACTS)

    def test_guide_lists_the_real_command_forms(self):
        body = brain.build_request(self.core, self.core.options, "тест")
        for form in ("громкость игры тридцать", "режим экранов только основной", "напомни через двадцать минут", "запиши в календарь"):
            self.assertIn(form, body["system"])

    def test_empty_answer_never_reaches_history_and_400_resets_it(self):
        brain.brain(self.core, "тест", post=lambda k, b: reply({"type": "thinking", "thinking": "..."}))
        self.assertEqual(self.core.said[-1], "Прости, я не понял")
        self.assertEqual(brain._history, [])
        brain._history = [{"role": "user", "content": "a"}, {"role": "assistant", "content": ""}]
        brain._last_used = __import__("time").time()
        body = brain.build_request(self.core, self.core.options, "дальше")
        self.assertEqual([m["content"] for m in body["messages"]], ["a", "дальше"])
        self.assertTrue(all(m["content"].strip() for m in body["messages"]))

        def bad(key, body):
            raise urllib.error.HTTPError("u", 400, "bad", {}, None)
        brain._history = [{"role": "user", "content": "x"}, {"role": "assistant", "content": "y"}]
        brain.brain(self.core, "привет", post=bad)
        self.assertEqual(brain._history, [])

    def test_history_is_kept_and_expires(self):
        brain.brain(self.core, "меня зовут Никита", post=lambda k, b: reply({"type": "text", "text": "Приятно."}))
        body = brain.build_request(self.core, self.core.options, "как меня зовут")
        self.assertEqual([m["role"] for m in body["messages"]], ["user", "assistant", "user"])
        brain._last_used -= 3600
        body = brain.build_request(self.core, self.core.options, "как меня зовут")
        self.assertEqual(len(body["messages"]), 1)


if __name__ == "__main__":
    unittest.main()
