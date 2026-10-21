"""Prepare a generated Capacitor project for local or CI packaging."""
import argparse
import re
import shutil
from pathlib import Path

parser = argparse.ArgumentParser()
parser.add_argument('--version', required=True)
parser.add_argument('--code', type=int, required=True)
parser.add_argument('--sdk')
args = parser.parse_args()
root = Path(__file__).resolve().parent
project = root / 'android'
gradle = project / 'app/build.gradle'
if not gradle.is_file():
    raise SystemExit('Run npm ci, npx cap add android, npx cap sync android, python apply_native.py first')
if not re.fullmatch(r'\d+\.\d+\.\d+', args.version) or not 1 <= args.code <= 2_100_000_000:
    raise SystemExit('Invalid version or versionCode')
text = gradle.read_text(encoding='utf-8')
text = re.sub(r'versionCode \d+', f'versionCode {args.code}', text)
text = re.sub(r'versionName "[^"]+"', f'versionName "{args.version}"', text)
gradle.write_text(text, encoding='utf-8')
assets = project / 'app/src/main/assets/public'
index = assets / 'index.html'
index.write_text(index.read_text(encoding='utf-8').replace('__VERSION__', f'v{args.version}'), encoding='utf-8')
shutil.copytree(root / 'resources/res', project / 'app/src/main/res', dirs_exist_ok=True)
if args.sdk:
    (project / 'local.properties').write_text(f'sdk.dir={Path(args.sdk).resolve().as_posix()}\n', encoding='utf-8')
print(f'Prepared Android {args.version}, versionCode {args.code}')
