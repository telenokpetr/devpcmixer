"""Isolated HTTP checks using generated audio; no real microphone or playback."""
import io
import json
import math
import socket
import struct
import subprocess
import sys
import tempfile
import time
import urllib.error
import urllib.request
import wave
from pathlib import Path


def pcm(rate=16000, channels=1, seconds=.2):
    out = io.BytesIO()
    with wave.open(out, 'wb') as wav:
        wav.setnchannels(channels)
        wav.setsampwidth(2)
        wav.setframerate(rate)
        wav.writeframes(b''.join(struct.pack('<h', int(math.sin(i * 440 * 2 * math.pi / rate) * 4000)) * channels for i in range(int(seconds * rate))))
    return out.getvalue()


with socket.socket() as sock:
    sock.bind(('127.0.0.1', 0))
    port = sock.getsockname()[1]
base = f'http://127.0.0.1:{port}'


def request(path, data=None, headers=None, method=None):
    req = urllib.request.Request(base + path, data=data, headers=headers or {}, method=method)
    try:
        with urllib.request.urlopen(req, timeout=10) as response:
            return response.status, response.read(), response.headers
    except urllib.error.HTTPError as error:
        return error.code, error.read(), error.headers


with tempfile.TemporaryDirectory(prefix='frodo-mic-fixture-') as folder:
    process = subprocess.Popen(['dotnet', str(Path(sys.argv[1]).resolve()), '--port', str(port), '--data-dir', folder], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    try:
        for attempt in range(60):
            try:
                if request('/api/info')[0] == 200:
                    break
            except OSError:
                time.sleep(.1)
        else:
            raise AssertionError('Receiver did not start')
        assert json.loads(request('/api/info')[1])['product'] == 'frodo-mic-test'
        assert request('/api/setup', headers={'Origin': 'https://foreign.example'})[0] == 403
        assert request('/api/setup', headers={'Host': 'foreign.example'})[0] == 403
        wav = pcm()
        assert request('/api/clips', wav, {'Content-Type': 'audio/wav'})[0] == 401
        pin = json.loads(request('/api/setup')[1])['pin']
        assert request('/api/pair', b'{"pin":"wrong"}', {'Content-Type': 'application/json'})[0] == 403
        status, body, _ = request('/api/pair', json.dumps({'pin': pin}).encode(), {'Content-Type': 'application/json'})
        assert status == 200
        auth = {'Content-Type': 'audio/wav', 'Authorization': 'Bearer ' + json.loads(body)['token']}
        assert request('/api/clips', b'bad wave file' * 10, auth)[0] == 400
        assert request('/api/clips', pcm(rate=44100), auth)[0] == 400
        assert request('/api/clips', pcm(channels=2), auth)[0] == 400
        assert request('/api/clips', pcm(seconds=.05), auth)[0] == 400
        assert request('/api/clips', b'\0' * 2_000_000, auth)[0] == 413
        assert request('/api/clips', wav, {**auth, 'Origin':'https://foreign.example'})[0] == 403
        status, body, _ = request('/api/clips', wav, auth)
        assert status == 200, body
        clip = json.loads(body)
        assert clip['seconds'] == .2 and clip['sampleRate'] == 16000
        assert request('/api/clips/' + clip['id'] + '.wav')[1] == wav
        assert len(json.loads(request('/api/clips')[1])) == 1
        assert request('/api/clips/not-a-clip.wav')[0] == 404
        for _ in range(21):
            assert request('/api/clips', wav, auth)[0] == 200
        assert len(json.loads(request('/api/clips')[1])) == 20
        assert len(list(Path(folder).glob('*.wav'))) == 20
        assert request('/api/clips/' + clip['id'] + '.wav')[0] == 404
        assert request('/api/stop', b'', {'Origin': 'https://foreign.example'})[0] == 403
        assert request('/api/stop', b'')[0] == 200
        process.wait(timeout=10)
        process = subprocess.Popen(['dotnet', str(Path(sys.argv[1]).resolve()), '--port', str(port), '--data-dir', folder], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        for attempt in range(60):
            try:
                status, data, _ = request('/api/clips')
                if status == 200:
                    break
            except OSError:
                time.sleep(.1)
        assert len(json.loads(data)) == 20, 'retained clips survive a receiver restart'
        assert request('/api/clips', wav, auth)[0] == 401, 'old tokens expire at restart'
        assert request('/api/stop', b'')[0] == 200
        process.wait(timeout=10)
        print('PASS: pairing, origin/host guards, authentication, WAV format/duration/size, exact audio transfer, retention, restart and stop')
    finally:
        if process.poll() is None:
            process.terminate()
            process.wait(timeout=10)
