# Воспроизведение речи Ирины на планшете через агент DeckPanel
# Плагин для голосового помощника Ирина (Irene Voice Assistant). Включается в options/core.json: "playWavEngineId": "deckpanel".
#
# mode (plugin_playwav_deckpanel.json):
#   ipad  — говорит планшет; если планшетов нет или агент недоступен, Ирина говорит на ПК сама (по умолчанию)
#   both  — и планшет, и ПК
#   pc    — только ПК

import os
import sys

from vacore import VACore

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import zdp  # noqa: E402

modname = os.path.basename(__file__)[:-3]
_last_text = ""


def start(core: VACore):
    return {
        "name": "PlayWav через планшет DeckPanel",
        "version": "1.0",
        "require_online": False,
        "default_options": {"mode": "ipad"},
        "playwav": {"deckpanel": (init, playwav)},
    }


def start_with_options(core: VACore, manifest: dict):
    pass


def init(core: VACore):
    pass


def _local(filename):
    import numpy
    import sounddevice
    import soundfile
    data, rate = soundfile.read(filename, dtype="float32")
    silence = numpy.zeros((int(rate * 0.35),) + data.shape[1:])     # тишина в конце: последнее слово не обрезается
    sounddevice.play(numpy.concatenate((data, silence)), rate)
    sounddevice.wait()


def playwav(core: VACore, wavfile: str):
    filename = os.path.dirname(__file__) + "/../" + wavfile
    mode = core.plugin_options(modname).get("mode", "ipad")
    delivered = None
    if mode != "pc":
        try:
            with open(filename, "rb") as f:
                delivered = zdp.speak(core, f.read(), getattr(core, "last_spoken_text", "") or "")
        except OSError:
            delivered = None
    if mode == "pc" or mode == "both" or not delivered:
        _local(filename)
    elif delivered:
        # планшет проигрывает сам; ждём примерно столько, сколько длится речь, чтобы фразы не накладывались
        try:
            import soundfile
            info = soundfile.info(filename)
            import time
            time.sleep(min(info.duration, 60))
        except Exception:
            pass
