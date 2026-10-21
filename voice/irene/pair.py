"""Получает токен устройства для плагина Ирины: запускать один раз.

    python pair.py 123456 [127.0.0.1:4780]

PIN берётся из окна 📱 в панели DeckPanel (кнопка в шапке) или из меню трея. Токен печатается и, если рядом есть папка
Irene-Voice-Assistant\\options, записывается в options\\plugin_zdeckpanel.json.
"""
import json
import os
import sys
import urllib.error
import urllib.request


def main() -> int:
    if len(sys.argv) < 2:
        print(__doc__)
        return 1
    pin = sys.argv[1]
    host = sys.argv[2] if len(sys.argv) > 2 else "127.0.0.1:4780"
    request = urllib.request.Request(
        "http://%s/api/widget/pair" % host,
        data=json.dumps({"pin": pin, "name": "Ирина (голосовой помощник)"}).encode("utf-8"),
        headers={"Content-Type": "application/json"},
        method="POST",
    )
    try:
        with urllib.request.urlopen(request, timeout=10) as response:
            token = json.loads(response.read().decode("utf-8"))["token"]
    except urllib.error.HTTPError as error:
        print("Не подошёл PIN:", error.read().decode("utf-8", "replace"))
        return 2
    except Exception as error:
        print("Нет связи с агентом DeckPanel:", error)
        return 2

    print("Токен получен.")
    for candidate in ("Irene-Voice-Assistant", os.path.join("..", "Irene-Voice-Assistant"), "."):
        options_dir = os.path.join(candidate, "options")
        if os.path.isdir(options_dir):
            path = os.path.join(options_dir, "plugin_zdeckpanel.json")
            data = {"v": "1.0", "host": host, "token": token, "speak": True}
            with open(path, "w", encoding="utf-8") as file:
                json.dump(data, file, ensure_ascii=False, indent=2)
            print("Записано:", path)
            return 0
    print("Папка options не найдена: вставьте токен в options\\plugin_zdeckpanel.json вручную:")
    print(token)
    return 0


if __name__ == "__main__":
    sys.exit(main())
