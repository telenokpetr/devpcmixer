"""Генератор значков DeckPanel: три фейдера микшера на тёмном скруглённом квадрате.

Запуск: python assets/icon/make_icons.py
Один источник геометрии рисует всё: SVG (панель, лаунчер), PNG (PWA), ICO (exe, трей, установщик)
и значки Android (обычные, круглые, слой adaptive icon). Файлы записываются в нужные папки проекта.
Нужен Pillow (pip install pillow).
"""
from pathlib import Path

from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parents[2]

BG_TOP = "#1d212b"
BG_BOTTOM = "#0f1115"
TRACK = "#323a4b"
KNOB = "#f4f5f7"
# цвета каналов в панели: Game, Chat, Music
FADERS = [  # (x центра, y ручки, цвет)
    (316, 640, "#ffc83d"),
    (512, 372, "#3b82f6"),
    (708, 504, "#22c55e"),
]
TRACK_W, TRACK_TOP, TRACK_BOTTOM = 64, 220, 804
KNOB_W, KNOB_H = 168, 92
CANVAS = 1024


def hex_rgb(h):
    h = h.lstrip("#")
    return tuple(int(h[i:i + 2], 16) for i in (0, 2, 4))


def draw_content(d, scale, ox, oy):
    """Фейдеры: дорожка, цветная заливка снизу до ручки и сама ручка."""
    def p(x, y):
        return (ox + x * scale, oy + y * scale)

    for x, ky, color in FADERS:
        d.rounded_rectangle([*p(x - TRACK_W / 2, TRACK_TOP), *p(x + TRACK_W / 2, TRACK_BOTTOM)], radius=TRACK_W / 2 * scale, fill=TRACK)
        d.rounded_rectangle([*p(x - TRACK_W / 2, ky), *p(x + TRACK_W / 2, TRACK_BOTTOM)], radius=TRACK_W / 2 * scale, fill=color)
        d.rounded_rectangle([*p(x - KNOB_W / 2, ky - KNOB_H / 2), *p(x + KNOB_W / 2, ky + KNOB_H / 2)], radius=26 * scale, fill=KNOB, outline=color, width=max(1, round(14 * scale)))


def gradient_bg(size):
    top, bottom = hex_rgb(BG_TOP), hex_rgb(BG_BOTTOM)
    img = Image.new("RGB", (size, size))
    px = img.load()
    for y in range(size):
        t = y / (size - 1)
        row = tuple(round(top[i] + (bottom[i] - top[i]) * t) for i in range(3))
        for x in range(size):
            px[x, y] = row
    return img


def render(size, kind="icon"):
    """kind: icon (скруглённый квадрат), round (круг), maskable (на всю плитку, содержимое в безопасной зоне),
    foreground (прозрачный слой adaptive icon, содержимое в центральных двух третях)."""
    big = 1024 if size <= 1024 else size
    s = big / CANVAS
    if kind == "foreground":
        layer = Image.new("RGBA", (big, big), (0, 0, 0, 0))
        inner = 0.62
        draw_content(ImageDraw.Draw(layer), s * inner, big * (1 - inner) / 2, big * (1 - inner) / 2)
        return layer.resize((size, size), Image.LANCZOS)

    base = gradient_bg(big).convert("RGBA")
    inner = {"icon": 0.9, "round": 0.78, "maskable": 0.74}[kind]
    draw_content(ImageDraw.Draw(base), s * inner, big * (1 - inner) / 2, big * (1 - inner) / 2)
    mask = Image.new("L", (big, big), 0)
    md = ImageDraw.Draw(mask)
    if kind == "icon":
        md.rounded_rectangle([0, 0, big - 1, big - 1], radius=big * 0.22, fill=255)
    elif kind == "round":
        md.ellipse([0, 0, big - 1, big - 1], fill=255)
    else:
        md.rectangle([0, 0, big, big], fill=255)
    base.putalpha(mask)
    return base.resize((size, size), Image.LANCZOS)


def svg_source():
    parts = [
        '<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 1024 1024">',
        f'<defs><linearGradient id="bg" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="{BG_TOP}"/><stop offset="1" stop-color="{BG_BOTTOM}"/></linearGradient></defs>',
        '<rect width="1024" height="1024" rx="226" fill="url(#bg)"/>',
        '<g transform="translate(51.2 51.2) scale(0.9)">',
    ]
    for x, ky, color in FADERS:
        parts.append(f'<rect x="{x - TRACK_W / 2}" y="{TRACK_TOP}" width="{TRACK_W}" height="{TRACK_BOTTOM - TRACK_TOP}" rx="{TRACK_W / 2}" fill="{TRACK}"/>')
        parts.append(f'<rect x="{x - TRACK_W / 2}" y="{ky}" width="{TRACK_W}" height="{TRACK_BOTTOM - ky}" rx="{TRACK_W / 2}" fill="{color}"/>')
        parts.append(f'<rect x="{x - KNOB_W / 2}" y="{ky - KNOB_H / 2}" width="{KNOB_W}" height="{KNOB_H}" rx="26" fill="{KNOB}" stroke="{color}" stroke-width="14"/>')
    parts.append("</g></svg>")
    return "".join(parts)


def save(img, path):
    path.parent.mkdir(parents=True, exist_ok=True)
    img.save(path)


def main():
    svg = svg_source()
    for target in (ROOT / "assets/icon/deckpanel.svg", ROOT / "panel/public/favicon.svg", ROOT / "android/www/icon.svg"):
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_text(svg, encoding="utf-8")

    # PWA и вкладка браузера
    save(render(192), ROOT / "panel/public/icons/icon-192.png")
    save(render(512), ROOT / "panel/public/icons/icon-512.png")
    save(render(512, "maskable"), ROOT / "panel/public/icons/icon-maskable.png")

    # Windows: exe, трей (читается из ресурса), установщик
    ico_sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
    ico = render(256)
    ico_path = ROOT / "agent/DeckPanel.Agent/Assets/deckpanel.ico"
    ico_path.parent.mkdir(parents=True, exist_ok=True)
    ico.save(ico_path, format="ICO", sizes=[(s, s) for s in ico_sizes])

    # Android: обычные и круглые значки по плотностям, слой adaptive icon (108 dp)
    legacy = {"mdpi": 48, "hdpi": 72, "xhdpi": 96, "xxhdpi": 144, "xxxhdpi": 192}
    adaptive = {"mdpi": 108, "hdpi": 162, "xhdpi": 216, "xxhdpi": 324, "xxxhdpi": 432}
    res = ROOT / "android/resources/res"
    for density, px in legacy.items():
        save(render(px), res / f"mipmap-{density}/ic_launcher.png")
        save(render(px, "round"), res / f"mipmap-{density}/ic_launcher_round.png")
        save(render(adaptive[density], "foreground"), res / f"mipmap-{density}/ic_launcher_foreground.png")
    (res / "mipmap-anydpi-v26").mkdir(parents=True, exist_ok=True)
    adaptive_xml = (
        '<?xml version="1.0" encoding="utf-8"?>\n'
        '<adaptive-icon xmlns:android="http://schemas.android.com/apk/res/android">\n'
        '    <background android:drawable="@color/ic_launcher_background"/>\n'
        '    <foreground android:drawable="@mipmap/ic_launcher_foreground"/>\n'
        '</adaptive-icon>\n'
    )
    (res / "mipmap-anydpi-v26/ic_launcher.xml").write_text(adaptive_xml, encoding="utf-8")
    (res / "mipmap-anydpi-v26/ic_launcher_round.xml").write_text(adaptive_xml, encoding="utf-8")
    (res / "values").mkdir(parents=True, exist_ok=True)
    (res / "values/ic_launcher_background.xml").write_text(
        '<?xml version="1.0" encoding="utf-8"?>\n<resources>\n    <color name="ic_launcher_background">#171a21</color>\n</resources>\n',
        encoding="utf-8")

    # большой значок для витрины и документации
    save(render(512), ROOT / "assets/icon/deckpanel-512.png")
    print("Значки записаны")


if __name__ == "__main__":
    main()
