"""Bake the arcade announcer using Windows PowerShell and the English desktop voice."""

import array
import base64
import math
import subprocess
import wave
from pathlib import Path

DEST = Path(__file__).resolve().parents[1] / "unity/Assets/Resources/DollFight/Audio"
RATE = 22050
LINES = {
    "ready": "Ready?",
    "fight": "Fight!",
    "counter": "Counter!",
    "guard-crush": "Guard crush!",
    "perfect": "Perfect!",
    "ko": "Kay oh!",
}

# Write a dry mono take; the Unity player only ever reads the finished WAVs.
SYNTHESIZE = """
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
Add-Type -AssemblyName System.Speech
$voice = New-Object System.Speech.Synthesis.SpeechSynthesizer
try {
    $voice.SelectVoice('Microsoft Zira Desktop')
    $format = New-Object System.Speech.AudioFormat.SpeechAudioFormatInfo(
        22050, [System.Speech.AudioFormat.AudioBitsPerSample]::Sixteen,
        [System.Speech.AudioFormat.AudioChannel]::Mono)
    $audio = New-Object System.IO.MemoryStream
    $voice.SetOutputToAudioStream($audio, $format)
    $ssml = '<speak version="1.0" xmlns="http://www.w3.org/2001/10/synthesis" xml:lang="en-US">' +
        '<prosody pitch="-14%" rate="+5%"><emphasis level="strong">LINE</emphasis></prosody>' +
        '</speak>'
    $voice.SpeakSsml($ssml)
    [Convert]::ToBase64String($audio.ToArray())
} finally { $voice.Dispose() }
"""


def render(pcm: bytes, output: Path) -> None:
    samples = array.array("h", pcm)
    peak = max(abs(v) for v in samples)
    # Leave the onset and trailing consonants intact while removing the TTS pause.
    voiced = [i for i, v in enumerate(samples) if abs(v) > peak * 0.003]
    samples = samples[max(0, voiced[0] - RATE // 100) : voiced[-1] + RATE // 50]
    echo = round(0.073 * RATE)
    mixed = [0.0] * (len(samples) + echo)
    for i, sample in enumerate(samples):
        value = math.tanh(1.6 * sample / peak)
        mixed[i] += value
        mixed[i + echo] += 0.15 * value
    gain = 28500 / max(abs(v) for v in mixed)
    with wave.open(str(output), "wb") as dst:
        dst.setparams((1, 2, RATE, 0, "NONE", "not compressed"))
        dst.writeframes(array.array("h", (round(v * gain) for v in mixed)).tobytes())


if __name__ == "__main__":
    for key, line in LINES.items():
        script = base64.b64encode(SYNTHESIZE.replace("LINE", line).encode("utf-16le")).decode()
        pcm = subprocess.check_output(["powershell.exe", "-NoProfile", "-EncodedCommand", script])
        render(base64.b64decode(pcm), DEST / f"announcer-{key}.wav")
