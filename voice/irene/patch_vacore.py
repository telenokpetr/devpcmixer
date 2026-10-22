"""Подключает DeckPanel к ядру Ирины (vacore.py), повторный запуск ничего не меняет:

  1. «мозг» Фродо: нераспознанная фраза передаётся core.fallback_handler (plugin_zbrain.py);
  2. страница статуса: ядро сообщает события core.event_hook("heard" | "said", текст) (plugin_zstatus.py).

    python patch_vacore.py "C:\\путь\\к\\Irene-Voice-Assistant"

Перед правкой рядом сохраняется vacore.py.bak-brain.
"""
import os
import shutil
import sys

PATCHES = [
    ("fallback_handler",
     """            # if not founded
            if self.context == None:
                # no context
                self.say(self.plugin_options("core")["replyNoCommandFound"])""",
     """            # if not founded
            if self.context == None:
                # no context
                handler = getattr(self, "fallback_handler", None)   # DeckPanel: свободная речь (plugin_zbrain)
                if handler is not None and is_first_call:
                    handler(self, command)
                    return
                self.say(self.plugin_options("core")["replyNoCommandFound"])"""),
    ("def _emit(",
     """    def play_voice_assistant_speech(self,text_to_speech:str):
        self.lastSay = text_to_speech""",
     """    def _emit(self, kind, text):                        # DeckPanel: события для страницы статуса (plugin_zstatus)
        hook = getattr(self, "event_hook", None)
        if hook is not None:
            try:
                hook(kind, text)
            except Exception:
                pass

    def play_voice_assistant_speech(self,text_to_speech:str):
        self._emit("said", text_to_speech)
        self.lastSay = text_to_speech"""),
    ("self._emit(\"heard\", command_options)",
     """                        self.execute_next(command_options, None)
                        haveRun = True""",
     """                        self._emit("heard", command_options)
                        self.execute_next(command_options, None)
                        haveRun = True"""),
    ("self._emit(\"heard\", voice_input_str)",
     """                self.execute_next(voice_input_str, self.context)
                haveRun = True""",
     """                self._emit("heard", voice_input_str)
                self.execute_next(voice_input_str, self.context)
                haveRun = True"""),
]


def main():
    if len(sys.argv) < 2:
        print(__doc__)
        return 1
    path = os.path.join(sys.argv[1], "vacore.py")
    with open(path, encoding="utf-8") as f:
        text = f.read()
    changed = 0
    for mark, old, new in PATCHES:
        if mark in text:
            continue
        if old not in text:
            print("Не нашёл место для правки «%s»: версия Ирины отличается" % mark)
            return 2
        text = text.replace(old, new, 1)
        changed += 1
    if not changed:
        print("Уже подключено")
        return 0
    if not os.path.exists(path + ".bak-brain"):
        shutil.copyfile(path, path + ".bak-brain")
    with open(path, "w", encoding="utf-8", newline="") as f:
        f.write(text)
    print("Готово: vacore.py обновлён (%d правок), копия в vacore.py.bak-brain" % changed)
    return 0


if __name__ == "__main__":
    sys.exit(main())
