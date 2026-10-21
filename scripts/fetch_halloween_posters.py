"""Скачивает афиши старых фильмов ужасов из Wikimedia Commons для часов темы «Хэллоуин».

Берутся только файлы с лицензией «общественное достояние» (по данным самой страницы файла). Для каждого сохраняются уменьшенная
копия (по умолчанию 360 пикселей по ширине), название, год, ссылка на страницу файла, автор и лицензия: panel/public/halloween/manifest.json.
    python scripts/fetch_halloween_posters.py
"""
import json
import os
import re
import sys
import time
import urllib.parse
import urllib.request

API = "https://commons.wikimedia.org/w/api.php"
OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "panel", "public", "halloween")
UA = "DeckPanel-posters/1.0 (personal project; contact via GitHub)"
WIDTH = 360
LIMIT = 30

# (название на экране, год, запрос для поиска)
FILMS = [
    ("НОСФЕРАТУ", 1922, "Nosferatu 1922 poster"),
    ("КАБИНЕТ ДОКТОРА КАЛИГАРИ", 1920, "Cabinet of Dr. Caligari 1920 poster"),
    ("ПРИЗРАК ОПЕРЫ", 1925, "Phantom of the Opera 1925 poster"),
    ("НОЧЬ ЖИВЫХ МЕРТВЕЦОВ", 1968, "Night of the Living Dead 1968 poster"),
    ("ГОЛЕМ", 1920, "Der Golem 1920 poster"),
    ("ДОКТОР ДЖЕКИЛЛ И МИСТЕР ХАЙД", 1920, "Dr. Jekyll and Mr. Hyde 1920 poster"),
    ("ХЭКСАН", 1922, "Häxan 1922 poster"),
    ("КОТ И КАНАРЕЙКА", 1927, "The Cat and the Canary 1927 poster"),
    ("ГОРБУН ИЗ НОТР-ДАМА", 1923, "Hunchback of Notre Dame 1923 poster"),
    ("ЧЕЛОВЕК, КОТОРЫЙ СМЕЁТСЯ", 1928, "The Man Who Laughs 1928 poster"),
    ("ПОТЕРЯННЫЙ МИР", 1925, "The Lost World 1925 poster"),
    ("ФАУСТ", 1926, "Faust 1926 poster Murnau"),
    ("МЕТРОПОЛИС", 1927, "Metropolis 1927 poster"),
    ("КАБИНЕТ ВОСКОВЫХ ФИГУР", 1924, "Waxworks 1924 poster Das Wachsfigurenkabinett"),
    ("РУКИ ОРЛАКА", 1924, "Orlacs Hände 1924 poster"),
    ("ВАМПИР", 1932, "Vampyr 1932 poster Dreyer"),
    ("ЛЕТУЧАЯ МЫШЬ", 1926, "The Bat 1926 poster"),
    ("ПРИЗРАЧНАЯ ПОВОЗКА", 1921, "The Phantom Carriage 1921 poster"),
    ("ДОКТОР МАБУЗЕ", 1922, "Dr. Mabuse der Spieler 1922 poster"),
    ("ТРОЕ НЕЧЕСТИВЫХ", 1925, "The Unholy Three 1925 poster"),
    ("АЛРАУНЕ", 1928, "Alraune 1928 poster"),
    ("ПРАЖСКИЙ СТУДЕНТ", 1926, "Der Student von Prag 1926 poster"),
    ("КАРНАВАЛ ДУШ", 1962, "Carnival of Souls 1962 poster"),
    ("МАГАЗИНЧИК УЖАСОВ", 1960, "The Little Shop of Horrors 1960 poster"),
    ("ДОМ НА ПРОКЛЯТОМ ХОЛМЕ", 1959, "House on Haunted Hill 1959 poster"),
    ("ПЛАН 9 ИЗ ОТКРЫТОГО КОСМОСА", 1959, "Plan 9 from Outer Space 1959 poster"),
    ("ПОСЛЕДНИЙ ЧЕЛОВЕК НА ЗЕМЛЕ", 1964, "The Last Man on Earth 1964 poster"),
    ("МОНСТР", 1925, "The Monster 1925 poster Lon Chaney"),
    ("ЛОНДОН ПОСЛЕ ПОЛУНОЧИ", 1927, "London After Midnight 1927 poster"),
    ("ДЕМОН ИЗ ГЛУБИН", 1958, "The Brain That Wouldn't Die 1962 poster"),
    ("БЕЛЫЙ ЗОМБИ", 1932, "White Zombie 1932 poster"),
    # дополнительные запросы: дозаполняют набор, уже скачанные названия пропускаются
    ("НОСФЕРАТУ", 1922, "Nosferatu Murnau film poster Prana"),
    ("ХЭКСАН", 1922, "Haxan Witchcraft Through the Ages poster"),
    ("ВАМПИР", 1932, "Vampyr Dreyer film poster"),
    ("ДЕМЕНЦИЯ 13", 1963, "Dementia 13 1963 poster"),
    ("УЖАС", 1963, "The Terror 1963 Roger Corman poster"),
    ("ТАИНСТВЕННЫЙ ДОКТОР КЛИТТЕРХАУС", 1927, "The Bat Whispers poster"),
    ("МУМИЯ", 1932, "The Mummy 1932 poster"),
    ("ЧЕЛОВЕК-НЕВИДИМКА", 1933, "The Invisible Man 1933 poster"),
    ("ТАНЕЦ СМЕРТИ", 1920, "Der Müde Tod Destiny 1921 poster"),
    ("СТУДЕНТ ИЗ ПРАГИ", 1913, "Der Student von Prag 1913 poster"),
    ("ЖЕНЩИНА НА ЛУНЕ", 1929, "Frau im Mond 1929 poster"),
    ("НЕВЕРОЯТНЫЙ ЧЕЛОВЕК-ТАРАНТУЛ", 1957, "Tarantula 1955 poster"),
    ("КОШМАР ДРАКУЛЫ", 1958, "Horror of Dracula poster"),
    ("ВАМПИРЫ", 1915, "Les Vampires 1915 poster Feuillade"),
    ("БЕЛАЯ ДЬЯВОЛИЦА", 1920, "silent horror film poster 1920s lithograph"),
    ("ПРИЗРАК", 1925, "Phantom of the Opera Lon Chaney poster lobby card"),
    ("ВОЗВРАЩЕНИЕ ГОРБУНА", 1923, "Hunchback Notre Dame Lon Chaney one sheet"),
    ("КИНГ-КОНГ", 1933, "King Kong 1933 poster"),
    ("ДОМ ПРИЗРАКОВ", 1932, "The Old Dark House 1932 poster"),
    ("ЗОМБИ", 1936, "Revolt of the Zombies 1936 poster"),
    ("ЧУДОВИЩЕ ИЗ ГЛУБИН", 1953, "The Beast from 20000 Fathoms poster"),
    ("ЛЮДИ-КОШКИ", 1942, "Cat People 1942 poster"),
    ("ДОКТОР ИКС", 1932, "Doctor X 1932 poster"),
    ("ПРИЗРАЧНЫЙ ПОЕЗД", 1927, "The Ghost Train 1927 poster"),
    ("ТЕНИ", 1923, "Schatten Eine nächtliche Halluzination poster"),
]

PD_HINTS = ("public domain", "pd-", "pd ", "cc0", "no known copyright", "pd-us", "pd-old", "pd-art")


def call(params):
    url = API + "?" + urllib.parse.urlencode(params)
    for attempt in range(6):
        req = urllib.request.Request(url, headers={"User-Agent": UA})
        try:
            with urllib.request.urlopen(req, timeout=30) as response:
                time.sleep(1.5)                                    # пауза между запросами: Commons ограничивает частоту
                return json.loads(response.read().decode("utf-8"))
        except urllib.error.HTTPError as error:
            if error.code != 429:
                raise
            wait = 15 * (attempt + 1)
            print("  лимит запросов, жду %d с" % wait)
            time.sleep(wait)
    raise RuntimeError("Commons не отвечает: слишком много запросов")


def is_public_domain(meta):
    name = (meta.get("LicenseShortName", {}).get("value") or "").lower()
    usage = (meta.get("UsageTerms", {}).get("value") or "").lower()
    return any(h in name or h in usage for h in PD_HINTS)


def find(query, keywords):
    data = call({"action": "query", "list": "search", "srsearch": query, "srnamespace": 6, "srlimit": 12, "format": "json"})
    titles = [item["title"] for item in data.get("query", {}).get("search", [])]
    if not titles:
        return None
    info = call({
        "action": "query", "titles": "|".join(titles), "prop": "imageinfo", "iiprop": "url|mime|size|extmetadata", "iiurlwidth": WIDTH, "format": "json",
    })
    best = None
    for page in info.get("query", {}).get("pages", {}).values():
        ii = (page.get("imageinfo") or [None])[0]
        if not ii or ii.get("mime") not in ("image/jpeg", "image/png"):
            continue
        title = page.get("title", "").lower()
        if not any(k in title for k in keywords):
            continue
        meta = ii.get("extmetadata", {})
        if not is_public_domain(meta):
            continue
        if ii.get("height", 0) < ii.get("width", 1):            # афиши вертикальные; горизонтальные кадры пропускаем
            continue
        score = (1 if "poster" in title or "affiche" in title or "plakat" in title else 0, ii.get("height", 0))
        if best is None or score > best[0]:
            best = (score, page["title"], ii, meta)
    return best


def slug(text):
    return re.sub(r"[^a-z0-9]+", "-", text.lower()).strip("-")[:40]


def main():
    os.makedirs(OUT, exist_ok=True)
    manifest, seen = [], set()
    manifest_path = os.path.join(OUT, "manifest.json")
    if os.path.exists(manifest_path):                             # дозаполняем: уже скачанные афиши остаются
        with open(manifest_path, encoding="utf-8") as f:
            manifest = json.load(f)
        seen = {m["commons"] for m in manifest}
    have = {m["title"] for m in manifest}
    for index, (title, year, query) in enumerate(FILMS):
        if title in have or len(manifest) >= LIMIT:
            continue
        words = [w.lower() for w in re.findall(r"[A-Za-zÄäÖöÜüß]{4,}", query) if w.lower() not in ("poster", "sheet", "one")][:2]
        try:
            found = find(query, words)
        except Exception as error:                                  # сеть или API недоступны: идём дальше
            print("  сбой запроса:", error)
            found = None
        if not found or found[2].get("descriptionurl") in seen:
            print("[-] %-34s не найдено" % title)
            continue
        _, page_title, ii, meta = found
        seen.add(ii.get("descriptionurl"))
        have.add(title)
        file_name = "%02d-%s.jpg" % (len(manifest) + 1, slug(query.split(" poster")[0]))
        try:
            req = urllib.request.Request(ii.get("thumburl") or ii["url"], headers={"User-Agent": UA})
            with urllib.request.urlopen(req, timeout=60) as response:
                data = response.read()
        except Exception as error:
            print("[-] %-34s не скачалось: %s" % (title, error))
            continue
        with open(os.path.join(OUT, file_name), "wb") as f:
            f.write(data)
        author = re.sub(r"<[^>]+>", "", meta.get("Artist", {}).get("value") or "").strip()
        manifest.append({
            "file": file_name, "title": title, "year": year, "commons": ii.get("descriptionurl"), "license": meta.get("LicenseShortName", {}).get("value"),
            "author": author[:120], "bytes": len(data),
        })
        print("[+] %-34s %s  %s  %d КБ" % (title, file_name, meta.get("LicenseShortName", {}).get("value"), len(data) // 1024))
        time.sleep(0.6)                                             # не нагружаем сервер
    with open(os.path.join(OUT, "manifest.json"), "w", encoding="utf-8") as f:
        json.dump(manifest, f, ensure_ascii=False, indent=1)
    print("Готово: %d афиш, общий размер %.1f МБ" % (len(manifest), sum(m["bytes"] for m in manifest) / 1e6))


if __name__ == "__main__":
    sys.exit(main())
