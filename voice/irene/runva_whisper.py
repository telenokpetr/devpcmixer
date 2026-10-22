"""Запуск Ирины с распознаванием речи на Whisper вместо Vosk (замена runva_vosk.py).

    python runva_whisper.py -d 1            (номер или часть названия микрофона; список: python runva_whisper.py -l)

Слушает микрофон, выделяет фразы по громкости (пауза 0,7 с завершает фразу), отправляет их на whisper_server.py и передаёт текст ядру Ирины
так же, как это делал Vosk. Если сервер не отвечает, завершается с кодом 3, чтобы start-frodo.bat запустил Vosk.
"""
import argparse
import json
import queue
import re
import sys
import time
import urllib.error
import urllib.request

import numpy as np
import sounddevice as sd

from vacore import VACore

RATE = 16000
BLOCK = 320                                   # 20 мс
SERVER = "http://127.0.0.1:4790"
# Whisper на тишине и шуме «дописывает» привычные фразы из субтитров; такие ответы отбрасываем
HALLUCINATIONS = ("субтитры", "продолжение следует", "спасибо за просмотр", "редактор субтитров", "корректор", "подписывайтесь",
                  "thank you for watching", "dimatorzok")

mic_blocked = False


def block_mic():
    global mic_blocked
    mic_blocked = True


def int_or_str(text):
    try:
        return int(text)
    except ValueError:
        return text


def clean(text):
    """Приводит текст к виду, который ждёт ядро: строчные буквы без знаков препинания."""
    text = text.lower().replace("ё", "е")
    text = re.sub(r"[^\w\s]", " ", text)
    return re.sub(r"\s+", " ", text).strip()


def is_hallucination(text):
    low = text.lower()
    return not low.strip() or any(h in low for h in HALLUCINATIONS)


def transcribe(pcm):
    request = urllib.request.Request(SERVER + "/transcribe", data=pcm, method="POST", headers={"Content-Type": "application/octet-stream"})
    with urllib.request.urlopen(request, timeout=30) as response:
        return json.loads(response.read().decode("utf-8"))


def wait_for_server(seconds=120):
    deadline = time.time() + seconds
    while time.time() < deadline:
        try:
            with urllib.request.urlopen(SERVER + "/health", timeout=2) as response:
                if json.loads(response.read().decode("utf-8")).get("ok"):
                    return True
        except (urllib.error.URLError, OSError, ValueError):
            pass
        time.sleep(2)
    return False


class Segmenter:
    """Выделяет фразы из потока блоков: начало по громкости, конец по паузе. Порог подстраивается под шум."""

    def __init__(self):
        self.noise = 0.004
        self.pre = []                          # последние блоки перед началом речи
        self.speech = []
        self.active = False
        self.loud = 0
        self.quiet = 0

    def feed(self, block):
        rms = float(np.sqrt(np.mean(block.astype(np.float32) ** 2))) / 32768.0
        threshold = max(0.008, self.noise * 3.5)
        if not self.active:
            self.pre.append(block); self.pre = self.pre[-15:]       # 0,3 с запаса перед началом
            if rms > threshold:
                self.loud += 1
                if self.loud >= 3:
                    self.active = True; self.speech = list(self.pre); self.quiet = 0
            else:
                self.loud = 0
                self.noise = 0.98 * self.noise + 0.02 * rms
            return None
        self.speech.append(block)
        self.quiet = self.quiet + 1 if rms <= threshold else 0
        if self.quiet >= 35 or len(self.speech) >= 600:             # пауза 0,7 с или 12 секунд
            pcm = np.concatenate(self.speech)
            self.active = False; self.loud = 0; self.speech = []; self.pre = []
            return pcm if len(pcm) >= RATE * 0.45 else None
        return None


def main():
    global mic_blocked
    parser = argparse.ArgumentParser()
    parser.add_argument("-l", "--list-devices", action="store_true")
    parser.add_argument("-d", "--device", type=int_or_str)
    args = parser.parse_args()
    if args.list_devices:
        print(sd.query_devices())
        return 0
    print("Жду сервер Whisper…", flush=True)
    if not wait_for_server():
        print("Сервер Whisper не отвечает", flush=True)
        return 3
    audio_queue = queue.Queue(maxsize=400)

    def callback(indata, frames, time_info, status):
        if not mic_blocked:
            try:
                audio_queue.put_nowait(indata[:, 0].copy())
            except queue.Full:
                pass

    core = VACore()
    core.init_with_plugins()
    segmenter = Segmenter()
    with sd.InputStream(samplerate=RATE, blocksize=BLOCK, device=args.device, dtype="int16", channels=1, callback=callback):
        print("Фродо слушает (Whisper)", flush=True)
        while True:
            try:
                block = audio_queue.get(timeout=0.5)
            except queue.Empty:
                core._update_timers()
                continue
            pcm = segmenter.feed(block)
            core._update_timers()
            if pcm is None:
                continue
            try:
                answer = transcribe(pcm.tobytes())
            except (urllib.error.URLError, OSError, ValueError) as error:
                print("Whisper: сбой связи:", type(error).__name__, flush=True)
                continue
            text = answer.get("text", "")
            print("Whisper: «%s» (%.1f с речи, %d мс)" % (text, len(pcm) / RATE, answer.get("ms", 0)), flush=True)
            if is_hallucination(text):
                continue
            core.run_input_str(clean(text), block_mic)
            while not audio_queue.empty():                        # всё, что записалось, пока помощник говорил, выбрасываем
                audio_queue.get_nowait()
            mic_blocked = False
            segmenter = Segmenter()


if __name__ == "__main__":
    try:
        sys.exit(main())
    except KeyboardInterrupt:
        print("\nГотово")
