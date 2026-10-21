"""Build the offline clock vocabulary. Requires edge-tts and ffmpeg at build time only."""
import asyncio
import json
import shutil
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / '.build-tools/tts-runtime'))
import edge_tts

OUT = ROOT / 'panel/public/speech'
EN = 'zero one two three four five six seven eight nine ten eleven twelve thirteen fourteen fifteen sixteen seventeen eighteen nineteen'.split()
ES = 'cero uno dos tres cuatro cinco seis siete ocho nueve diez once doce trece catorce quince dieciséis diecisiete dieciocho diecinueve veinte veintiuno veintidós veintitrés veinticuatro veinticinco veintiséis veintisiete veintiocho veintinueve'.split()


def number(value, language):
    if language == 'en':
        if value < 20:
            return EN[value]
        if value == 100:
            return 'one hundred'
        tens = ['', '', 'twenty', 'thirty', 'forty', 'fifty', 'sixty', 'seventy', 'eighty', 'ninety'][value // 10]
        return tens + ('-' + EN[value % 10] if value % 10 else '')
    if value < 30:
        return ES[value]
    if value == 100:
        return 'cien'
    tens = ['', '', '', 'treinta', 'cuarenta', 'cincuenta', 'sesenta', 'setenta', 'ochenta', 'noventa'][value // 10]
    return tens + (' y ' + ES[value % 10] if value % 10 else '')


def vocabulary(language):
    items = {'n' + str(n): number(n, language) for n in range(101)}
    for hour in range(24):
        h = hour % 12 or 12
        if language == 'en':
            period = 'in the morning' if hour < 12 else 'in the afternoon' if hour < 18 else 'in the evening'
            items['h' + str(hour)] = ('Local time: twelve noon.' if hour == 12 else 'Local time: twelve midnight.' if hour == 0 else "Local time: " + number(h, language) + " o'clock " + period + '.')
        else:
            period = 'de la madrugada' if hour < 6 else 'de la mañana' if hour < 12 else 'de la tarde' if hour < 20 else 'de la noche'
            items['h' + str(hour)] = 'Hora local. ' + ('Es la una' if h == 1 else 'Son las ' + number(h, language)) + ' ' + period + '.'
    items['h12'] = "Local time: twelve o'clock." if language == 'en' else 'Hora local. Son las doce.'
    phrases = {
        'en': {'weather': 'Current weather.', 'forecast': 'Weather forecast.', 'temperature': 'Temperature in degrees Celsius:', 'feels': 'Feels like, in degrees Celsius:', 'wind': 'Wind speed in meters per second:', 'humidity': 'Humidity in percent:', 'minus': 'minus', 'point': 'point', 'unavailable': 'Current weather is unavailable.', 'clear': 'Clear skies.', 'mostly-clear': 'Mostly clear.', 'cloudy': 'Cloudy.', 'overcast': 'Overcast.', 'fog': 'Fog.', 'drizzle': 'Drizzle.', 'rain': 'Rain.', 'snow': 'Snow.', 'showers': 'Rain showers.', 'storm': 'Thunderstorms.'},
        'es': {'weather': 'El tiempo actual.', 'forecast': 'El pronóstico del tiempo.', 'temperature': 'Temperatura en grados Celsius:', 'feels': 'Sensación térmica en grados Celsius:', 'wind': 'Velocidad del viento en metros por segundo:', 'humidity': 'Humedad en porcentaje:', 'minus': 'menos', 'point': 'coma', 'unavailable': 'El tiempo actual no está disponible.', 'clear': 'Cielo despejado.', 'mostly-clear': 'Mayormente despejado.', 'cloudy': 'Nublado.', 'overcast': 'Cielo cubierto.', 'fog': 'Niebla.', 'drizzle': 'Llovizna.', 'rain': 'Lluvia.', 'snow': 'Nieve.', 'showers': 'Chubascos.', 'storm': 'Tormentas.'},
    }
    items.update(phrases[language])
    return items


async def main():
    ffmpeg = shutil.which('ffmpeg')
    if not ffmpeg:
        raise RuntimeError('ffmpeg is required')
    manifest = {'rate': '-20%', 'languages': {}}
    previous = json.loads((OUT / 'manifest.json').read_text(encoding='utf-8')) if (OUT / 'manifest.json').exists() else {}
    semaphore = asyncio.Semaphore(3)
    async def generate(language, voice, key, text):
        destination = OUT / language / (key + '.mp3')
        prior = previous.get('languages', {}).get(language, {})
        if destination.exists() and destination.stat().st_size > 1000 and prior.get('voice') == voice and prior.get('clips', {}).get(key) == text and previous.get('rate') == '-20%':
            return
        destination.parent.mkdir(parents=True, exist_ok=True)
        async with semaphore:
            raw = destination.with_suffix('.raw.mp3')
            for attempt in range(4):
                try:
                    await edge_tts.Communicate(text, voice, rate='-20%').save(str(raw))
                    break
                except Exception:
                    if attempt == 3:
                        raise
                    await asyncio.sleep(1 + attempt * 2)
            filters = 'silenceremove=start_periods=1:start_threshold=-50dB:start_silence=0.05,areverse,silenceremove=start_periods=1:start_threshold=-50dB:start_silence=0.05,areverse,apad=pad_dur=0.14,loudnorm=I=-16:TP=-1.5:LRA=7'
            process = await asyncio.create_subprocess_exec(ffmpeg, '-y', '-hide_banner', '-loglevel', 'error', '-i', str(raw), '-af', filters, '-ar', '24000', '-ac', '1', '-c:a', 'libmp3lame', '-b:a', '64k', str(destination))
            if await process.wait():
                raise RuntimeError('Audio conversion failed: ' + key)
            raw.unlink()
    jobs = []
    for language, voice in [('en', 'en-GB-RyanNeural'), ('es', 'es-ES-AlvaroNeural')]:
        words = vocabulary(language)
        manifest['languages'][language] = {'voice': voice, 'clips': words}
        jobs.extend(generate(language, voice, key, text) for key, text in words.items())
    await asyncio.gather(*jobs)
    (OUT / 'manifest.json').write_text(json.dumps(manifest, ensure_ascii=False, indent=2) + '\n', encoding='utf-8')
    print('Built', sum(len(x['clips']) for x in manifest['languages'].values()), 'offline speech clips', flush=True)


if __name__ == '__main__':
    asyncio.run(main())
