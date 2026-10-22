"""Подключает «мозг» Фродо (plugin_zbrain.py) к ядру Ирины: нераспознанная фраза передаётся core.fallback_handler.

    python patch_vacore.py "C:\\путь\\к\\Irene-Voice-Assistant"

Перед правкой рядом сохраняется vacore.py.bak-brain. Повторный запуск ничего не меняет.
"""
import os
import shutil
import sys

MARK = "# DeckPanel: свободная речь"
OLD = """            # if not founded
            if self.context == None:
                # no context
                self.say(self.plugin_options("core")["replyNoCommandFound"])"""
NEW = """            # if not founded
            if self.context == None:
                # no context
                handler = getattr(self, "fallback_handler", None)   # DeckPanel: свободная речь (plugin_zbrain)
                if handler is not None and is_first_call:
                    handler(self, command)
                    return
                self.say(self.plugin_options("core")["replyNoCommandFound"])"""


def main():
    if len(sys.argv) < 2:
        print(__doc__)
        return 1
    path = os.path.join(sys.argv[1], "vacore.py")
    with open(path, encoding="utf-8") as f:
        text = f.read()
    if MARK in text:
        print("Уже подключено")
        return 0
    if OLD not in text:
        print("Не нашёл место для правки: версия Ирины отличается")
        return 2
    shutil.copyfile(path, path + ".bak-brain")
    with open(path, "w", encoding="utf-8", newline="") as f:
        f.write(text.replace(OLD, NEW, 1))
    print("Готово: vacore.py обновлён, копия в vacore.py.bak-brain")
    return 0


if __name__ == "__main__":
    sys.exit(main())
