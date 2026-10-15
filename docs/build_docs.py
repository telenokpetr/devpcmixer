"""Собирает справку из docs/USER_GUIDE.md в panel/public/help.html.

Запуск: python docs/build_docs.py   (нужен пакет markdown: pip install markdown)
Страницу раздаёт агент по адресу /help.html, она же копируется в установщик. CI проверяет, что она не устарела.
"""
from pathlib import Path

import markdown
from markdown.extensions.toc import slugify_unicode

ROOT = Path(__file__).resolve().parents[1]
SRC = ROOT / "docs" / "USER_GUIDE.md"
OUT = ROOT / "panel" / "public" / "help.html"

PAGE = """<!doctype html>
<html lang="ru">
<head>
<meta charset="utf-8" />
<meta name="viewport" content="width=device-width, initial-scale=1" />
<title>DeckPanel: руководство</title>
<link rel="icon" type="image/svg+xml" href="/favicon.svg" />
<style>
  @font-face {{ font-family: "Helvetica Neue"; src: url("/fonts/HelveticaNeue-Roman.otf") format("opentype"); font-weight: 400; }}
  @font-face {{ font-family: "Helvetica Neue"; src: url("/fonts/HelveticaNeue-Bold.otf") format("opentype"); font-weight: 700; }}
  :root {{ color-scheme: light dark; --bg: #ffffff; --fg: #1b1f27; --muted: #5b6475; --line: #dde1e8; --code: #f1f3f6; --accent: #6D3AE6; }}
  @media (prefers-color-scheme: dark) {{ :root {{ --bg: #07090C; --fg: #F2F3F5; --muted: #A3ABB8; --line: rgba(255,255,255,.1); --code: #0D1117; --accent: #A78BFA; }} }}
  html {{ scroll-behavior: smooth; }}
  body {{ margin: 0; background: var(--bg); color: var(--fg); font: 16px/1.6 "Helvetica Neue", Helvetica, Arial, system-ui, sans-serif; }}
  main {{ max-width: 860px; margin: 0 auto; padding: 24px 16px 80px; }}
  h1 {{ font-size: 28px; margin: 0 0 8px; }} h2 {{ font-size: 22px; margin-top: 40px; padding-top: 12px; border-top: 1px solid var(--line); }} h3 {{ font-size: 17px; margin-top: 24px; }}
  a {{ color: var(--accent); }} code {{ background: var(--code); padding: 1px 6px; border-radius: 6px; font-size: 0.92em; }}
  pre {{ background: var(--code); padding: 12px; border-radius: 10px; overflow-x: auto; }} pre code {{ padding: 0; background: none; }}
  blockquote {{ margin: 12px 0; padding: 4px 14px; border-left: 4px solid var(--accent); color: var(--muted); }}
  table {{ border-collapse: collapse; width: 100%; display: block; overflow-x: auto; }} th, td {{ border: 1px solid var(--line); padding: 8px 10px; text-align: left; vertical-align: top; }} th {{ background: var(--code); }}
  .back {{ display: inline-block; margin-bottom: 12px; }}
</style>
</head>
<body>
<main>
<a class="back" href="/">← К панели</a>
{body}
</main>
</body>
</html>
"""


def build():
    text = SRC.read_text(encoding="utf-8")
    body = markdown.markdown(text, extensions=["tables", "fenced_code", "sane_lists", "toc"],
                             extension_configs={"toc": {"slugify": slugify_unicode}})
    OUT.write_text(PAGE.format(body=body), encoding="utf-8", newline="\n")
    print("Справка записана:", OUT)


if __name__ == "__main__":
    build()
