"""Render the original stereo sound effects used by the two live ultimates."""

import wave
from pathlib import Path

import numpy as np

RATE = 48_000
ROOT = Path(__file__).resolve().parents[1]
OUTPUT = ROOT / "unity/Assets/Resources/DollFight/Audio"


def time_axis(seconds):
    return np.arange(round(RATE * seconds)) / RATE


def envelope(t, attack, decay):
    return (1 - np.exp(-t / attack)) * np.exp(-t / decay)


class Sound:
    def __init__(self, seconds, seed):
        self.samples = np.zeros((round(RATE * seconds), 2))
        self.random = np.random.default_rng(seed)

    def noise(self, length, low, high):
        signal = self.random.standard_normal(length)
        freq = np.fft.rfftfreq(length, 1 / RATE)
        high_pass = freq**3 / (freq**3 + low**3)
        low_pass = 1 / (1 + (freq / high) ** 4)
        result = np.fft.irfft(np.fft.rfft(signal) * high_pass * low_pass, n=length)
        return result / np.std(result)

    def add(self, when, signal, volume, pan=0):
        start = round(when * RATE)
        count = min(len(signal), len(self.samples) - start)
        if count <= 0:
            return
        balance = np.array([np.cos((pan + 1) * np.pi / 4), np.sin((pan + 1) * np.pi / 4)])
        self.samples[start : start + count] += signal[:count, None] * volume * balance

    def swell(self, when, seconds, band, volume, pan):
        t = time_axis(seconds)
        shape = np.sin(np.pi * t / seconds) ** 1.65
        flutter = 0.80 + 0.20 * np.sin(2 * np.pi * (8 * t + 9 * t * t))
        self.add(when, self.noise(len(t), *band) * shape * flutter, volume, pan)

    def bass_hit(self, when, volume, dark=False):
        t = time_axis(1.03)
        sweep = 34 * t + (34 if dark else 56) * 0.08 * (1 - np.exp(-t / 0.08))
        sub = np.sin(2 * np.pi * sweep) * envelope(t, 0.006, 0.21 if dark else 0.15)
        grit = self.noise(len(t), 85, 680 if dark else 1340) * envelope(t, 0.002, 0.14)
        clap = self.noise(len(t), 430, 4100) * envelope(t, 0.001, 0.042)
        self.add(when, 0.67 * sub + 0.26 * grit + 0.17 * clap, volume)

    def write(self, name):
        samples = np.tanh(self.samples * 1.11)
        ramp = np.linspace(1, 0, round(RATE * 0.12))
        samples[-len(ramp) :] *= ramp[:, None]
        peak = np.max(np.abs(samples))
        pcm = (32767 * samples * (0.84 / peak)).astype("<i2")
        with wave.open(str(OUTPUT / name), "wb") as file:
            file.setparams((2, 2, RATE, 0, "NONE", "not compressed"))
            file.writeframes(pcm.tobytes())


def ember():
    audio = Sound(4.62, 1662)
    # Corkscrewing wind, ignition and a single combustion hit on the lift.
    audio.swell(0.09, 0.84, (180, 2200), 0.15, -0.54)
    audio.swell(0.85, 1.20, (240, 3100), 0.23, 0.52)
    audio.swell(1.91, 0.82, (125, 2180), 0.24, -0.23)
    t = time_axis(2.43)
    phase = 75 * t + 86 * t**2 + 21 * t**3
    shimmer = np.sin(2 * np.pi * phase + 0.5 * np.sin(320 * t)) * np.sin(np.pi * t / 2.43) ** 1.6
    audio.add(0.10, shimmer, 0.095, -0.09)
    audio.bass_hit(2.76, 1.12)
    audio.swell(2.77, 0.79, (470, 5800), 0.26, 0.15)
    for _ in range(26):
        t = time_axis(0.065)
        when = 2.81 + audio.random.random() * 1.39
        grain = audio.noise(len(t), 850, 7100) * envelope(t, 0.0007, 0.012)
        audio.add(when, grain, 0.18 * np.exp(-(when - 2.81)), audio.random.uniform(-0.92, 0.92))
    audio.write("ultimate-ember.wav")


def stone():
    audio = Sound(4.80, 3210)
    t = time_axis(2.20)
    grind = audio.noise(len(t), 34, 320) * envelope(t, 0.19, 0.65)
    audio.add(0.08, grind, 0.19)
    # The heel drops at 1.00, then the floor takes the full weight at 2.96.
    audio.bass_hit(1.00, 0.61, dark=True)
    audio.swell(1.49, 0.81, (155, 2250), 0.14, -0.43)
    audio.swell(2.19, 0.76, (105, 1900), 0.21, 0.23)
    audio.bass_hit(2.96, 1.32, dark=True)
    audio.swell(2.98, 0.94, (115, 1230), 0.19, 0.25)
    for _ in range(22):
        t = time_axis(0.19)
        pitch = audio.random.uniform(170, 740)
        crack = audio.noise(len(t), 390, 3500) * envelope(t, 0.0007, 0.017)
        resonant = np.sin(2 * np.pi * pitch * t) + 0.35 * np.sin(2 * np.pi * pitch * 2.44 * t)
        when = 2.98 + audio.random.random() ** 1.8 * 1.30
        audio.add(
            when,
            0.49 * crack + 0.25 * resonant * envelope(t, 0.001, 0.045),
            0.29 * np.exp(-1.6 * (when - 2.98)),
            audio.random.uniform(-0.94, 0.94),
        )
    audio.write("ultimate-stone.wav")


if __name__ == "__main__":
    ember()
    stone()
