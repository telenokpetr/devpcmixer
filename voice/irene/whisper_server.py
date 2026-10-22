"""Локальное распознавание речи для Ирины на Whisper (GPU). Запускается системным Python, где стоят openai-whisper и torch с CUDA.

    python whisper_server.py [--model large-v3] [--port 4790]

POST /transcribe: тело — сырые отсчёты int16, 16 кГц, моно; ответ {"text": "...", "ms": 640}.
Слушает только 127.0.0.1. Тишину и типичные «выдумки» Whisper («Субтитры сделал…») отбрасывает по вероятности речи и уверенности.
"""
import argparse
import json
import sys
import time

import numpy as np
import torch
import whisper
from flask import Flask, Response, request

PROMPT = ("Фродо Бэггинс, Фродо, громкость игры тридцать, тише, громче, выключи звук, пауза, продолжи, следующий трек, "
          "напомни через пять минут, что у меня сегодня, режим экранов, микс на зрителей, какая погода, температура процессора.")

app = Flask(__name__)
state = {"model": None, "device": "cpu"}


def transcribe(audio, prompt=PROMPT):
    result = state["model"].transcribe(
        audio, language="ru", fp16=state["device"] == "cuda", temperature=0.0, beam_size=5, condition_on_previous_text=False,
        initial_prompt=prompt, no_speech_threshold=0.6, logprob_threshold=-1.0, compression_ratio_threshold=2.4)
    parts = []
    for segment in result.get("segments", []):
        if segment["no_speech_prob"] > 0.6 and segment["avg_logprob"] < -1.0:
            continue
        parts.append(segment["text"].strip())
    return " ".join(p for p in parts if p).strip()


@app.post("/transcribe")
def transcribe_route():
    raw = request.get_data()
    if len(raw) < 3200 or len(raw) > 16000 * 2 * 30:                 # от 0,1 до 30 секунд
        return Response(json.dumps({"text": "", "ms": 0}), mimetype="application/json")
    started = time.time()
    audio = np.frombuffer(raw, dtype=np.int16).astype(np.float32) / 32768.0
    text = transcribe(audio)
    return Response(json.dumps({"text": text, "ms": int((time.time() - started) * 1000)}, ensure_ascii=False), mimetype="application/json")


@app.get("/health")
def health():
    return {"ok": state["model"] is not None, "device": state["device"]}


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--model", default="large-v3")
    parser.add_argument("--port", type=int, default=4790)
    args = parser.parse_args()
    state["device"] = "cuda" if torch.cuda.is_available() else "cpu"
    print("Whisper: загрузка модели %s на %s…" % (args.model, state["device"]), flush=True)
    state["model"] = whisper.load_model(args.model, device=state["device"])
    transcribe(np.zeros(16000, dtype=np.float32))                     # прогрев: первый запрос иначе занимает секунды
    print("Whisper готов: http://127.0.0.1:%d" % args.port, flush=True)
    app.run(host="127.0.0.1", port=args.port, threaded=False)


if __name__ == "__main__":
    sys.exit(main())
