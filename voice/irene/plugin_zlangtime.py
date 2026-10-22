# Время вслух на другом языке
# Плагин для голосового помощника Ирина (Irene Voice Assistant).
#
# Примеры: «Фродо, скажи время по-английски», «который час по-испански», «время по-немецки».
# Английский читает голос Windows (Microsoft Zira, ничего скачивать не нужно). Остальные языки читают модели Silero:
# положите файл v3_es.pt, v3_de.pt, v3_fr.pt в папку silero_models рядом с Ириной (см. docs/VOICE.md). Без модели Ирина честно скажет,
# что голоса для этого языка нет. Речь проигрывается общим движком Ирины, поэтому идёт и на планшет.

import os
import subprocess
import sys
from datetime import datetime

modname = os.path.basename(__file__)[:-3]

# язык -> (корень слова в просьбе, название по-русски, шаблон фразы, голос SAPI или None, спикер Silero)
LANGUAGES = {
    "en": ("английск", "английском", "The time is {h12}:{m:02d} {ampm}.", "Zira", "en_0"),
    "es": ("испанск", "испанском", "Son las {h12}:{m:02d}.", None, "es_0"),
    "de": ("немецк", "немецком", "Es ist {h24} Uhr {m}.", None, "karlsson"),
    "fr": ("французск", "французском", "Il est {h24} heures {m}.", None, "fr_0"),
}

_models = {}


def start(core):
    return {
        "name": "Время на других языках",
        "version": "1.0",
        "require_online": False,
        "description": "Скажи время по-английски / по-испански / по-немецки / по-французски.",
        "default_options": {},
        "commands": {
            "скажи время по|время по|который час по|сколько времени по|скажи сколько времени по": cmd_time,
        },
    }


def start_with_options(core, manifest):
    pass


def find_language(phrase):
    """Язык по остатку фразы: «английски», «испански», «немецки». None, если язык не распознан."""
    words = (phrase or "").lower().replace("-", " ").split()
    for word in words:
        for code, (root, *_rest) in LANGUAGES.items():
            if word.startswith(root[:6]):
                return code
    return None


def time_phrase(code, now):
    """Фраза о времени на языке code."""
    template = LANGUAGES[code][2]
    h12 = now.hour % 12 or 12
    return template.format(h12=h12, h24=now.hour, m=now.minute, ampm="AM" if now.hour < 12 else "PM")


def _sapi_wav(text, voice, path):
    """Голос Windows записывает фразу в WAV. Текст передаётся через переменную окружения, чтобы не попасть в команду."""
    script = (
        "Add-Type -AssemblyName System.Speech;"
        "$s = New-Object System.Speech.Synthesis.SpeechSynthesizer;"
        "$v = $s.GetInstalledVoices() | Where-Object { $_.VoiceInfo.Name -like ('*' + $env:DP_VOICE + '*') } | Select-Object -First 1;"
        "if ($v) { $s.SelectVoice($v.VoiceInfo.Name) };"
        "$s.SetOutputToWaveFile($env:DP_PATH); $s.Speak($env:DP_TEXT); $s.Dispose()"
    )
    env = dict(os.environ, DP_TEXT=text, DP_VOICE=voice, DP_PATH=os.path.abspath(path))
    subprocess.run(["powershell", "-NoProfile", "-NonInteractive", "-Command", script], env=env, check=True, timeout=30,
                   stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)


def _silero_model_path(code):
    here = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), ".."))
    return os.path.join(here, "silero_models", "v3_%s.pt" % code)


def _silero_wav(code, text, path):
    import torch
    if code not in _models:
        _models[code] = torch.package.PackageImporter(_silero_model_path(code)).load_pickle("tts_models", "model")
        _models[code].to(torch.device("cpu"))
    model = _models[code]
    saved = model.save_wav(text=text, speaker=LANGUAGES[code][4], sample_rate=48000)
    os.replace(saved, path)


def speak_in(core, code, now=None, sapi=_sapi_wav, silero=_silero_wav):
    """Озвучивает время на языке code. Возвращает True, если речь запущена."""
    text = time_phrase(code, now or datetime.now())
    voice = LANGUAGES[code][3]
    path = core.get_tempfilename() + ".wav"
    try:
        if voice is not None and sys.platform == "win32":
            sapi(text, voice, path)
        elif os.path.exists(_silero_model_path(code)):
            silero(code, text, path)
        else:
            return False
        core.play_wav(path)
        return True
    finally:
        if os.path.exists(path):
            try:
                os.unlink(path)
            except OSError:
                pass


def cmd_time(core, phrase):
    code = find_language(phrase)
    if code is None:
        core.play_voice_assistant_speech("На каком языке? Скажи, например: время по-английски")
        return
    try:
        if not speak_in(core, code):
            core.play_voice_assistant_speech("Голос для этого языка не установлен")
    except Exception as error:                       # SAPI, torch или файл модели: помощник не должен падать
        print("Время на другом языке:", type(error).__name__, error)
        core.play_voice_assistant_speech("Не получилось произнести время на этом языке")
