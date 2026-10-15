"""Генератор схем подключения ESP32 для консоли DeckPanel.

Запуск: python hardware/wiring/make_wiring.py
Карты пинов лежат в таблицах ниже. Скрипт сверяет их с макросами в hardware/esp32/DeckPanel_ESP32.ino
и не рисует схему, если она расходится с прошивкой.
"""
import re
import sys
from pathlib import Path
from xml.sax.saxutils import escape

ROOT = Path(__file__).resolve().parent
INO = ROOT.parent / "esp32" / "DeckPanel_ESP32.ino"

BOARDS = {
    "esp32dev": {
        "title": "ESP32 DevKit v1 (ESP32-WROOM-32), окружение esp32dev",
        "sda": 21, "scl": 22, "neopixel": 2,
        "enc": [(18, 19, 23), (25, 26, 27), (32, 33, 14), (16, 17, 13)],
        "btn": [4, 5, 15, 12],
        "vin": "VIN (5 В)",
        "notes": [
            "GPIO12 и GPIO15 — ножки загрузки: не ставьте на них внешние подтяжки к 3V3 (при высоком уровне GPIO12 плата не загрузится).",
            "GPIO2 (DIN подсветки) тоже ножка загрузки: подсветку подключайте через резистор 330 Ом.",
        ],
    },
    "esp32s3": {
        "title": "ESP32-S3 DevKitC-1, окружение esp32s3",
        "sda": 8, "scl": 9, "neopixel": 14,
        "enc": [(1, 2, 38), (4, 5, 39), (6, 7, 40), (15, 16, 41)],
        "btn": [10, 11, 12, 13],
        "vin": "5V",
        "notes": [
            "Компьютер подключайте к порту USB, помеченному USB (родной USB-CDC), а не UART.",
            "Модули с Octal PSRAM (N8R8, N16R8) занимают GPIO 35–37: мы ими не пользуемся, но проверьте, что на вашей плате свободны GPIO 38–41.",
        ],
    },
}

COLORS = {"sig": "#1d4ed8", "gnd": "#111827", "3v3": "#dc2626", "5v": "#ea580c"}


def check_against_firmware():
    """Сверяет таблицы с макросами в прошивке: схема не должна расходиться с кодом."""
    text = INO.read_text(encoding="utf-8")
    blocks = re.split(r"#else", text.split("#if CONFIG_IDF_TARGET_ESP32S3", 1)[1], maxsplit=1)
    for name, block in (("esp32s3", blocks[0]), ("esp32dev", blocks[1])):
        b = BOARDS[name]
        sda = int(re.search(r"PIN_I2C_SDA\s+(\d+)", block).group(1))
        scl = int(re.search(r"PIN_I2C_SCL\s+(\d+)", block).group(1))
        neo = int(re.search(r"PIN_NEOPIXEL\s+(\d+)", block).group(1))
        table = re.search(r"ENCODER_PIN_TABLE\s+(\{.*\})", block).group(1)
        enc = [tuple(map(int, m)) for m in re.findall(r"\{\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)\s*\}", table)]
        btn = list(map(int, re.search(r"ACTION_PIN_TABLE\s+\{([^}]*)\}", block).group(1).split(",")))
        want = (b["sda"], b["scl"], b["neopixel"], b["enc"], b["btn"])
        got = (sda, scl, neo, enc, btn)
        if want != got:
            sys.exit(f"Схема {name} расходится с прошивкой:\n  схема    {want}\n  прошивка {got}")


def build_rows(b):
    """Список модулей; каждая строка: (подпись на модуле, подпись на плате, тип провода)."""
    modules = [("OLED SSD1306 128×64 (I²C, адрес 0x3C)", [
        ("VCC", "3V3", "3v3"), ("GND", "GND", "gnd"),
        ("SCL", f"GPIO{b['scl']}", "sig"), ("SDA", f"GPIO{b['sda']}", "sig"),
    ])]
    for i, (a, bb, sw) in enumerate(b["enc"], 1):
        modules.append((f"Энкодер {i} (EC11, трек {i})", [
            ("A", f"GPIO{a}", "sig"), ("C (общий)", "GND", "gnd"), ("B", f"GPIO{bb}", "sig"),
            ("SW (кнопка)", f"GPIO{sw}", "sig"), ("SW (второй контакт)", "GND", "gnd"),
        ]))
    for i, g in enumerate(b["btn"], 1):
        modules.append((f"Кнопка действия {i}", [("контакт 1", f"GPIO{g}", "sig"), ("контакт 2", "GND", "gnd")]))
    modules.append(("Подсветка WS2812B ×4 (опция)", [
        ("5V", b["vin"], "5v"), ("GND", "GND", "gnd"), ("DIN (через 330 Ом)", f"GPIO{b['neopixel']}", "sig"),
    ]))
    return modules


def board_svg(name):
    b = BOARDS[name]
    modules = build_rows(b)
    row_h, gap, top = 22, 16, 96
    esp_x, esp_w, mod_x, mod_w = 40, 190, 640, 420
    y = top
    items = []
    frames = []
    for title, rows in modules:
        y0 = y
        y += 26
        for mlabel, elabel, kind in rows:
            items.append((y + row_h / 2, mlabel, elabel, kind))
            y += row_h
        frames.append((y0, y, title))
        y += gap
    height = y + 70 + 24 * len(b["notes"])
    out = [
        f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 1100 {height}" font-family="Segoe UI, Arial, sans-serif" font-size="13">',
        f'<rect width="1100" height="{height}" fill="#ffffff"/>',
        f'<text x="40" y="38" font-size="22" font-weight="700" fill="#111827">Схема подключения: {escape(b["title"])}</text>',
        '<text x="40" y="62" fill="#4b5563">Кнопки и контакты энкодеров подключаются между пином и GND, внешние резисторы не нужны (внутренняя подтяжка включена в прошивке).</text>',
        f'<rect x="{esp_x}" y="{top - 8}" width="{esp_w}" height="{y - gap - top + 16}" rx="10" fill="#e0f2fe" stroke="#0369a1" stroke-width="2"/>',
        f'<text x="{esp_x + esp_w / 2}" y="{top + 12}" text-anchor="middle" font-weight="700" fill="#075985">ESP32</text>',
    ]
    for y0, y1, title in frames:
        out.append(f'<rect x="{mod_x}" y="{y0}" width="{mod_w}" height="{y1 - y0}" rx="8" fill="#f9fafb" stroke="#9ca3af"/>')
        out.append(f'<text x="{mod_x + 12}" y="{y0 + 17}" font-weight="700" fill="#111827">{escape(title)}</text>')
    for yy, mlabel, elabel, kind in items:
        c = COLORS[kind]
        out.append(f'<line x1="{esp_x + esp_w}" y1="{yy}" x2="{mod_x}" y2="{yy}" stroke="{c}" stroke-width="2.4"/>')
        out.append(f'<circle cx="{esp_x + esp_w}" cy="{yy}" r="4" fill="{c}"/><circle cx="{mod_x}" cy="{yy}" r="4" fill="{c}"/>')
        out.append(f'<text x="{esp_x + esp_w - 12}" y="{yy + 4}" text-anchor="end" font-weight="600" fill="#075985">{escape(elabel)}</text>')
        out.append(f'<text x="{mod_x + 14}" y="{yy + 4}" fill="#111827">{escape(mlabel)}</text>')
    ly = y - gap + 34
    out.append(f'<text x="40" y="{ly}" font-weight="700" fill="#111827">Цвета проводов:</text>')
    lx = 170
    for key, label in (("sig", "сигнал"), ("gnd", "GND"), ("3v3", "3,3 В"), ("5v", "5 В")):
        out.append(f'<line x1="{lx}" y1="{ly - 4}" x2="{lx + 30}" y2="{ly - 4}" stroke="{COLORS[key]}" stroke-width="3"/><text x="{lx + 38}" y="{ly}" fill="#111827">{label}</text>')
        lx += 120
    for n, note in enumerate(b["notes"]):
        out.append(f'<text x="40" y="{ly + 30 + 24 * n}" fill="#b45309">⚠ {escape(note)}</text>')
    out.append("</svg>")
    return "\n".join(out)


DETAILS = """<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 1100 560" font-family="Segoe UI, Arial, sans-serif" font-size="13">
<rect width="1100" height="560" fill="#ffffff"/>
<text x="40" y="38" font-size="22" font-weight="700" fill="#111827">Подробности: энкодер EC11, подсветка WS2812B, питание</text>

<text x="40" y="90" font-weight="700" fill="#111827">Энкодер EC11 с кнопкой (вид со стороны выводов)</text>
<rect x="60" y="130" width="200" height="110" rx="8" fill="#f3f4f6" stroke="#6b7280"/>
<text x="160" y="190" text-anchor="middle" fill="#6b7280">корпус EC11</text>
<g fill="#111827">
  <circle cx="90" cy="260" r="6"/><circle cx="160" cy="260" r="6"/><circle cx="230" cy="260" r="6"/>
  <circle cx="110" cy="118" r="6"/><circle cx="210" cy="118" r="6"/>
</g>
<text x="90" y="288" text-anchor="middle">A</text><text x="160" y="288" text-anchor="middle">C</text><text x="230" y="288" text-anchor="middle">B</text>
<text x="110" y="108" text-anchor="middle">SW</text><text x="210" y="108" text-anchor="middle">SW</text>
<text x="40" y="326" fill="#111827">A и B — в GPIO, C (средний вывод) — в GND.</text>
<text x="40" y="348" fill="#111827">Два боковых вывода SW — кнопка: один в GPIO, второй в GND.</text>
<text x="40" y="370" fill="#4b5563">Если ручка крутится в обратную сторону, поменяйте A и B местами.</text>

<text x="500" y="90" font-weight="700" fill="#111827">Подсветка WS2812B (4 светодиода по цепочке)</text>
<rect x="520" y="110" width="90" height="40" rx="6" fill="#e0f2fe" stroke="#0369a1"/><text x="565" y="135" text-anchor="middle">GPIO (DIN)</text>
<line x1="610" y1="130" x2="660" y2="130" stroke="#1d4ed8" stroke-width="2.4"/>
<rect x="660" y="118" width="50" height="24" rx="3" fill="#fef3c7" stroke="#92400e"/><text x="685" y="135" text-anchor="middle">330 Ом</text>
<line x1="710" y1="130" x2="760" y2="130" stroke="#1d4ed8" stroke-width="2.4"/>
<rect x="760" y="106" width="58" height="48" rx="6" fill="#f3f4f6" stroke="#6b7280"/><text x="789" y="135" text-anchor="middle">LED 1</text>
<rect x="830" y="106" width="58" height="48" rx="6" fill="#f3f4f6" stroke="#6b7280"/><text x="859" y="135" text-anchor="middle">LED 2</text>
<rect x="900" y="106" width="58" height="48" rx="6" fill="#f3f4f6" stroke="#6b7280"/><text x="929" y="135" text-anchor="middle">LED 3</text>
<rect x="970" y="106" width="58" height="48" rx="6" fill="#f3f4f6" stroke="#6b7280"/><text x="999" y="135" text-anchor="middle">LED 4</text>
<line x1="818" y1="130" x2="830" y2="130" stroke="#1d4ed8" stroke-width="2.4"/><line x1="888" y1="130" x2="900" y2="130" stroke="#1d4ed8" stroke-width="2.4"/><line x1="958" y1="130" x2="970" y2="130" stroke="#1d4ed8" stroke-width="2.4"/>
<text x="520" y="184" font-weight="600" fill="#111827">DOUT каждого светодиода — в DIN следующего.</text>
<text x="520" y="214" fill="#ea580c">+5 В (пин VIN или 5V платы, питание от USB)</text>
<line x1="520" y1="222" x2="1040" y2="222" stroke="#ea580c" stroke-width="3"/>
<line x1="560" y1="222" x2="560" y2="238" stroke="#111827"/><rect x="548" y="238" width="24" height="14" fill="#fef3c7" stroke="#92400e"/>
<line x1="560" y1="252" x2="560" y2="268" stroke="#111827"/>
<line x1="520" y1="268" x2="1040" y2="268" stroke="#111827" stroke-width="3"/>
<text x="520" y="288" fill="#111827">GND (общий с платой)</text>
<text x="590" y="250" fill="#111827">конденсатор 470–1000 мкФ (6,3 В и выше), плюс к +5 В</text>
<text x="520" y="322" fill="#111827">Ток: до 60 мА на светодиод, четыре штуки до 240 мА. USB выдержит.</text>
<text x="520" y="344" fill="#b45309">Внимание: сигнал 3,3 В с платы может не читаться светодиодами на 5 В.</text>
<text x="520" y="366" fill="#111827">Надёжнее поставить преобразователь уровня 74AHCT125 между GPIO и DIN,</text>
<text x="520" y="388" fill="#111827">либо запитать первый светодиод цепочки от 3,3 В: он усилит сигнал для остальных.</text>

<text x="40" y="430" font-weight="700" fill="#111827">Питание и общие правила</text>
<text x="40" y="456" fill="#111827">• Всё питается от USB-кабеля платы. Отдельный блок питания не нужен.</text>
<text x="40" y="478" fill="#111827">• Все GND (плата, дисплей, энкодеры, кнопки, подсветка) соединяются вместе.</text>
<text x="40" y="500" fill="#111827">• Дисплей питается от 3,3 В (пин 3V3), не от 5 В.</text>
<text x="40" y="522" fill="#111827">• Провода к энкодерам и кнопкам не длиннее 30 см.</text>
<text x="40" y="544" fill="#111827">• Первый раз соберите на макетной плате и проверьте командами из раздела «Тестирование через Serial Monitor» в README.</text>
</svg>
"""


def main():
    check_against_firmware()
    for name in BOARDS:
        (ROOT / f"wiring-{name}.svg").write_text(board_svg(name), encoding="utf-8")
    (ROOT / "wiring-details.svg").write_text(DETAILS, encoding="utf-8")
    print("Схемы записаны в", ROOT)


if __name__ == "__main__":
    main()
