#!/usr/bin/env python3
"""Deterministically synthesize original Doll Fight music and UI/combat cues.

Uses only the Python standard library. No recordings or external samples.
Run from any directory: python tools/generate_combat_soundscape.py
"""

from __future__ import annotations

import math
import random
import struct
import wave
from pathlib import Path

SAMPLE_RATE = 22050
OUTPUT_DIR = (
    Path(__file__).resolve().parents[1] / "unity" / "Assets" / "Resources" / "DollFight" / "Audio"
)
TAU = 2.0 * math.pi


def make_buffer(seconds: float) -> list[float]:
    return [0.0] * round(seconds * SAMPLE_RATE)


def envelope(t: float, duration: float, attack: float, release: float) -> float:
    """Simple click-free linear attack/release envelope."""
    return min(1.0, t / max(attack, 1e-6), (duration - t) / max(release, 1e-6))


def add_tone(
    buf: list[float],
    start: float,
    duration: float,
    frequency: float,
    amplitude: float,
    attack: float = 0.005,
    release: float = 0.08,
    harmonics: tuple[tuple[int, float], ...] = ((1, 1.0),),
) -> None:
    first = max(0, round(start * SAMPLE_RATE))
    count = min(round(duration * SAMPLE_RATE), len(buf) - first)
    for j in range(max(0, count)):
        t = j / SAMPLE_RATE
        env = max(0.0, envelope(t, duration, attack, release))
        value = sum(gain * math.sin(TAU * frequency * harmonic * t) for harmonic, gain in harmonics)
        buf[first + j] += amplitude * env * value


def add_bell(
    buf: list[float], start: float, frequency: float, amplitude: float, duration: float = 2.8
) -> None:
    partials = ((1.0, 1.0), (2.01, 0.38), (2.99, 0.20), (4.17, 0.10), (5.43, 0.06))
    first = round(start * SAMPLE_RATE)
    count = min(round(duration * SAMPLE_RATE), len(buf) - first)
    for j in range(max(0, count)):
        t = j / SAMPLE_RATE
        strike = 1.0 - math.exp(-t * 500.0)
        value = 0.0
        for ratio, gain in partials:
            value += (
                gain * math.sin(TAU * frequency * ratio * t) * math.exp(-t * (1.5 + ratio * 0.42))
            )
        buf[first + j] += amplitude * strike * value


def add_kick(
    buf: list[float], start: float, amplitude: float = 0.7, duration: float = 0.24
) -> None:
    first = round(start * SAMPLE_RATE)
    count = min(round(duration * SAMPLE_RATE), len(buf) - first)
    phase = 0.0
    for j in range(max(0, count)):
        t = j / SAMPLE_RATE
        frequency = 43.0 + 105.0 * math.exp(-t * 30.0)
        phase += TAU * frequency / SAMPLE_RATE
        body = math.sin(phase) * math.exp(-t * 17.0)
        click = math.sin(TAU * 1450.0 * t) * math.exp(-t * 180.0) * 0.12
        buf[first + j] += amplitude * (body + click) * min(1.0, t * 1200.0)


def add_noise_hit(
    buf: list[float],
    start: float,
    duration: float,
    amplitude: float,
    rng: random.Random,
    decay: float = 18.0,
    highpass: float = 0.65,
) -> None:
    first = round(start * SAMPLE_RATE)
    count = min(round(duration * SAMPLE_RATE), len(buf) - first)
    low = 0.0
    for j in range(max(0, count)):
        t = j / SAMPLE_RATE
        white = rng.uniform(-1.0, 1.0)
        low += 0.22 * (white - low)
        bright = white - highpass * low
        buf[first + j] += amplitude * bright * math.exp(-t * decay) * min(1.0, t * 1600.0)


def add_bass(
    buf: list[float], start: float, duration: float, frequency: float, amplitude: float
) -> None:
    add_tone(
        buf,
        start,
        duration,
        frequency,
        amplitude,
        attack=0.008,
        release=0.09,
        harmonics=((1, 1.0), (2, 0.27), (3, 0.12), (4, 0.05)),
    )


def add_delay_taps(buf: list[float], taps: tuple[tuple[float, float], ...]) -> None:
    dry = buf[:]
    for delay, gain in taps:
        offset = round(delay * SAMPLE_RATE)
        for i in range(offset, len(buf)):
            buf[i] += dry[i - offset] * gain


def filtered_air(
    buf: list[float], rng: random.Random, amplitude: float, movement: float = 0.0
) -> None:
    low = 0.0
    slower = 0.0
    for i in range(len(buf)):
        t = i / SAMPLE_RATE
        white = rng.uniform(-1.0, 1.0)
        low += 0.16 * (white - low)
        slower += 0.012 * (white - slower)
        air = low - slower
        drift = (
            0.62 + 0.20 * math.sin(TAU * (0.125 * t + movement)) + 0.12 * math.sin(TAU * 0.0625 * t)
        )
        buf[i] += amplitude * air * drift


def underground() -> list[float]:
    rng = random.Random(12011)
    buf = make_buffer(16.0)
    beat = 0.5  # 120 BPM
    roots = (36.71, 36.71, 43.65, 32.70)  # D1, D1, F1, C1
    for b in range(32):
        at = b * beat
        add_kick(buf, at, 0.68 if b % 4 == 0 else 0.56)
        if b % 4 in (1, 3):
            add_noise_hit(buf, at, 0.20, 0.24, rng, decay=22.0)
            add_tone(buf, at, 0.10, 185.0, 0.055, release=0.09, harmonics=((1, 1), (2, 0.4)))
        if b % 4 == 3:
            add_kick(buf, at + 0.375, 0.35, 0.16)
        for eighth in (0.0, 0.25):
            add_noise_hit(
                buf, at + eighth, 0.055, 0.055 if eighth else 0.072, rng, decay=75.0, highpass=0.9
            )
        root = roots[(b // 4) % len(roots)]
        note = root * (2.0 if b % 8 == 6 else 1.0)
        add_bass(buf, at + 0.025, 0.38, note, 0.23)
    # A restrained, detuned minor synth ostinato.
    for step in range(64):
        if step % 4 != 3:
            frequency = (293.66, 349.23, 440.0, 261.63)[(step // 8) % 4]
            add_tone(
                buf,
                step * 0.25,
                0.16,
                frequency,
                0.027,
                attack=0.008,
                release=0.12,
                harmonics=((1, 1.0), (2, 0.22), (3, 0.07)),
            )
    add_delay_taps(buf, ((0.125, 0.10), (0.25, 0.06)))
    return buf


def saint_maurice() -> list[float]:
    rng = random.Random(16042)
    buf = make_buffer(16.0)
    chords = (
        (146.83, 174.61, 220.00),
        (116.54, 146.83, 174.61),
        (130.81, 174.61, 220.00),
        (130.81, 164.81, 196.00),
    )
    for section, chord in enumerate(chords):
        for frequency in chord:
            add_tone(
                buf,
                section * 4.0,
                4.15,
                frequency,
                0.075,
                attack=1.15,
                release=1.3,
                harmonics=((1, 1.0), (2, 0.13), (3, 0.045)),
            )
            add_tone(buf, section * 4.0, 4.15, frequency * 1.003, 0.035, attack=1.4, release=1.25)
    for at, frequency, amp in (
        (0.75, 587.33, 0.19),
        (5.25, 440.0, 0.15),
        (9.0, 523.25, 0.17),
        (13.25, 349.23, 0.13),
    ):
        add_bell(buf, at, frequency, amp)
    filtered_air(buf, rng, 0.035, 0.2)
    add_delay_taps(buf, ((0.113, 0.16), (0.227, 0.12), (0.379, 0.09), (0.613, 0.06)))
    return buf


def cloud() -> list[float]:
    rng = random.Random(16093)
    buf = make_buffer(16.0)
    chords = (
        (220.0, 261.63, 329.63),
        (174.61, 220.0, 261.63),
        (130.81, 164.81, 196.0),
        (196.0, 246.94, 293.66),
    )
    for section, chord in enumerate(chords):
        for frequency in chord:
            add_tone(
                buf,
                section * 4.0,
                4.25,
                frequency,
                0.054,
                attack=1.25,
                release=1.45,
                harmonics=((1, 1.0), (2, 0.18), (3, 0.055)),
            )
            add_tone(buf, section * 4.0, 4.25, frequency * 0.5, 0.035, attack=1.0, release=1.3)
    filtered_air(buf, rng, 0.20, 0.4)
    # Soft high string harmonics drift above the pad.
    for at, frequency in ((1.0, 659.25), (5.0, 523.25), (9.0, 783.99), (13.0, 587.33)):
        add_tone(
            buf, at, 2.8, frequency, 0.025, attack=0.8, release=1.3, harmonics=((1, 1.0), (2, 0.10))
        )
    add_delay_taps(buf, ((0.173, 0.12), (0.347, 0.09), (0.557, 0.055)))
    return buf


def combat_stem(stage: str) -> tuple[list[float], list[float]]:
    """Eight bars of counterpoint on the same 120 BPM downbeat as the stage bed."""
    left, right, drums = (make_buffer(16.0) for _ in range(3))
    # Notes within each chord, and answers placed in eighth-note slots across a bar.
    if stage == "underground":
        chords = ((62, 65, 69, 72), (62, 65, 69, 74), (60, 65, 69, 72), (60, 64, 67, 70))
        phrases = (((1, 0), (3, 1), (4, 2), (7, 1)), ((1, 0), (2, 1), (5, 3), (6, 2)))
        fm_ratio, brightness, decay, echo = 1.0, 2.5, 8.0, 0.1875
    elif stage == "saint-maurice":
        chords = ((50, 57, 62, 65), (46, 53, 58, 62), (48, 53, 57, 65), (48, 55, 60, 64))
        phrases = (((0, 0), (3, 1), (6, 2)), ((0, 1), (5, 3)))
        fm_ratio, brightness, decay, echo = 2.01, 1.3, 3.6, 0.375
    elif stage == "cloud":
        chords = ((69, 72, 76, 79), (65, 69, 72, 76), (67, 72, 76, 79), (67, 71, 74, 81))
        phrases = (((0, 0), (2, 1), (3, 2), (6, 3)), ((1, 2), (4, 1), (7, 0)))
        fm_ratio, brightness, decay, echo = 2.0, 0.65, 5.0, 0.25
    else:
        raise ValueError(f"Unknown stage {stage}")

    rng = random.Random(2417)
    for bar in range(8):
        start = bar * 2.0
        chord = chords[bar % 4 if stage == "underground" else bar // 2]
        for slot, note in phrases[bar % 2]:
            frequency = 440.0 * 2 ** ((chord[note] - 69) / 12)
            first = round((start + slot * 0.25) * SAMPLE_RATE)
            delay = round(echo * SAMPLE_RATE)
            duration = 4.8 / decay
            near, far = (left, right) if (bar + note) % 2 == 0 else (right, left)
            for j in range(round(duration * SAMPLE_RATE)):
                t = j / SAMPLE_RATE
                phase = TAU * frequency * t
                fm = brightness * math.exp(-t * 18) * math.sin(phase * fm_ratio)
                shape = envelope(t, duration, 0.0045, 0.025) * math.exp(-t * decay)
                amplitude = (0.37 if slot in (0, 4) else 0.29) * shape
                sample = amplitude * math.sin(phase + fm)
                # Wrap the release and opposite-side echo through the loop boundary.
                pos = (first + j) % len(left)
                near[pos] += sample
                far[pos] += sample * 0.58
                far[(pos + delay) % len(left)] += sample * 0.27
        if stage == "underground":
            for slot in (2, 5, 7):
                add_noise_hit(drums, start + slot * 0.25, 0.08, 0.13, rng, decay=40)
            if bar % 2:
                add_kick(drums, start + 1.625, 0.24, 0.14)
        elif stage == "saint-maurice":
            for offset, gain in ((0.0, 0.56), (0.75, 0.20), (1.5, 0.32)):
                add_kick(drums, start + offset, gain, 0.34)
                add_noise_hit(drums, start + offset, 0.13, gain * 0.17, rng, decay=30)
        else:
            for offset, gain in ((0.0, 0.40), (1.0, 0.28), (1.75, 0.14)):
                add_kick(drums, start + offset, gain, 0.18)
            for slot in (1, 3, 5, 7):
                add_noise_hit(drums, start + slot * 0.25, 0.10, 0.13, rng, decay=32)
    for i, drum in enumerate(drums):
        left[i] += drum
        right[i] += drum
    return left, right


def whoosh(seconds: float, heavy: bool) -> list[float]:
    rng = random.Random(3102 if heavy else 3101)
    buf = make_buffer(seconds)
    low = 0.0
    phase = 0.0
    for i in range(len(buf)):
        t = i / SAMPLE_RATE
        x = t / seconds
        white = rng.uniform(-1.0, 1.0)
        coefficient = 0.10 + 0.26 * x
        low += coefficient * (white - low)
        body = low if heavy else white - 0.72 * low
        env = math.sin(math.pi * x) ** (1.4 if heavy else 1.8)
        frequency = (75.0 - 28.0 * x) if heavy else (170.0 + 230.0 * x)
        phase += TAU * frequency / SAMPLE_RATE
        tonal = math.sin(phase) * (0.20 if heavy else 0.07)
        buf[i] = env * ((0.95 if heavy else 0.62) * body + tonal)
    return buf


def ui_move() -> list[float]:
    buf = make_buffer(0.095)
    add_tone(
        buf,
        0.0,
        0.085,
        660.0,
        0.35,
        attack=0.002,
        release=0.065,
        harmonics=((1, 1.0), (2, 0.20), (3, 0.06)),
    )
    add_tone(buf, 0.012, 0.060, 990.0, 0.13, attack=0.002, release=0.05)
    return buf


def ui_confirm() -> list[float]:
    buf = make_buffer(0.25)
    for at, frequency in ((0.0, 523.25), (0.075, 659.25), (0.15, 783.99)):
        add_tone(
            buf,
            at,
            0.10,
            frequency,
            0.24,
            attack=0.003,
            release=0.075,
            harmonics=((1, 1.0), (2, 0.16), (3, 0.04)),
        )
    return buf


def ready() -> list[float]:
    buf = make_buffer(0.62)
    for at in (0.0, 0.20, 0.40):
        add_kick(buf, at, 0.50, 0.18)
        add_tone(
            buf, at, 0.14, 220.0, 0.13, attack=0.002, release=0.12, harmonics=((1, 1.0), (2, 0.24))
        )
    return buf


def fight() -> list[float]:
    rng = random.Random(4200)
    buf = make_buffer(0.65)
    add_kick(buf, 0.0, 0.95, 0.40)
    add_noise_hit(buf, 0.0, 0.42, 0.45, rng, decay=11.0)
    add_tone(
        buf,
        0.0,
        0.55,
        73.42,
        0.34,
        attack=0.002,
        release=0.38,
        harmonics=((1, 1.0), (2, 0.32), (3, 0.13)),
    )
    add_tone(
        buf, 0.015, 0.40, 293.66, 0.17, attack=0.003, release=0.34, harmonics=((1, 1.0), (2, 0.20))
    )
    return buf


def power_full() -> list[float]:
    buf = make_buffer(0.68)
    for at, frequency in ((0.0, 392.0), (0.10, 523.25), (0.20, 659.25), (0.31, 783.99)):
        add_tone(
            buf,
            at,
            0.35,
            frequency,
            0.16,
            attack=0.008,
            release=0.28,
            harmonics=((1, 1.0), (2, 0.20), (3, 0.06)),
        )
    add_bell(buf, 0.32, 1046.5, 0.09, duration=0.35)
    return buf


def ko_sub() -> list[float]:
    rng = random.Random(9900)
    buf = make_buffer(0.98)
    first = len(buf)
    phase = 0.0
    for i in range(first):
        t = i / SAMPLE_RATE
        frequency = 32.0 + 60.0 * math.exp(-t * 9.0)
        phase += TAU * frequency / SAMPLE_RATE
        env = min(1.0, t * 700.0) * math.exp(-t * 4.8) * max(0.0, (0.98 - t) / 0.16)
        buf[i] = 0.75 * math.sin(phase) * env
    add_kick(buf, 0.0, 0.48, 0.34)
    add_noise_hit(buf, 0.0, 0.35, 0.20, rng, decay=13.0)
    add_tone(
        buf, 0.07, 0.70, 49.0, 0.18, attack=0.015, release=0.45, harmonics=((1, 1.0), (2, 0.15))
    )
    return buf


def finish(buf: list[float], loop: bool = False, shared_peak: float = 0.0) -> list[float]:
    """Remove DC, normalize conservatively, and silence file boundaries."""
    mean = math.fsum(buf) / len(buf)
    buf = [sample - mean for sample in buf]
    peak = shared_peak or max(abs(sample) for sample in buf)
    if peak:
        gain = (0.90 if loop else 0.88) / peak
        buf = [sample * gain for sample in buf]
    fade = round((0.025 if loop else 0.004) * SAMPLE_RATE)
    for i in range(fade):
        buf[i] *= i / fade
        buf[-1 - i] *= i / fade
    # Fading a short, asymmetric transient can itself introduce a small DC shift.
    residual = math.fsum(buf) / len(buf)
    buf = [sample - residual for sample in buf]
    buf[0] = 0.0
    buf[-1] = 0.0
    return buf


def write_wav(path: Path, *channels: list[float]) -> None:
    pack_frame = struct.Struct("<" + "h" * len(channels)).pack
    pcm = bytearray()
    for frame in zip(*channels, strict=True):
        pcm.extend(pack_frame(*(max(-32768, min(32767, round(s * 32767.0))) for s in frame)))
    with wave.open(str(path), "wb") as output:
        output.setnchannels(len(channels))
        output.setsampwidth(2)
        output.setframerate(SAMPLE_RATE)
        output.writeframes(pcm)


def verify(
    path: Path, expected_seconds: float, loop: bool, channels: int = 1
) -> dict[str, float | int]:
    with wave.open(str(path), "rb") as source:
        assert source.getnchannels() == channels, f"{path.name}: wrong channel count"
        assert source.getsampwidth() == 2, f"{path.name}: not 16-bit"
        assert source.getframerate() == SAMPLE_RATE, f"{path.name}: wrong sample rate"
        count = source.getnframes()
        raw = source.readframes(count)
    values = struct.unpack(f"<{count * channels}h", raw)
    seconds = count / SAMPLE_RATE
    assert abs(seconds - expected_seconds) < 1.0 / SAMPLE_RATE, f"{path.name}: wrong duration"
    peak = max(abs(value) for value in values) / 32768.0
    offsets = [math.fsum(values[c::channels]) / count / 32768.0 for c in range(channels)]
    dc = max(offsets, key=abs)
    first = max(abs(value) for value in values[:channels])
    last = max(abs(value) for value in values[-channels:])
    assert peak < 0.95, f"{path.name}: peak too high ({peak:.4f})"
    assert abs(dc) < 0.001, f"{path.name}: DC offset too high ({dc:.6f})"
    assert first <= 1 and last <= 1, f"{path.name}: nonzero boundary"
    if loop:
        assert seconds == 16.0, f"{path.name}: loop is not 16 seconds"
    return {"seconds": seconds, "peak": peak, "dc": dc, "first": first, "last": last}


def main() -> None:
    OUTPUT_DIR.mkdir(parents=True, exist_ok=True)
    jobs = (
        ("bgm-underground.wav", 16.0, True, underground, "120 BPM underground drums and bass loop"),
        (
            "bgm-saint-maurice.wav",
            16.0,
            True,
            saint_maurice,
            "church pad, sparse bells and reverb loop",
        ),
        ("bgm-cloud.wav", 16.0, True, cloud, "wind, airy strings and pad loop"),
        ("whoosh-light.wav", 0.22, False, lambda: whoosh(0.22, False), "light attack whoosh"),
        ("whoosh-heavy.wav", 0.36, False, lambda: whoosh(0.36, True), "heavy attack whoosh"),
        ("ui-move.wav", 0.095, False, ui_move, "short UI navigation cue"),
        ("ui-confirm.wav", 0.25, False, ui_confirm, "rising UI confirmation cue"),
        ("ready.wav", 0.62, False, ready, "three-beat countdown cue"),
        ("fight.wav", 0.65, False, fight, "fight-start impact and drums"),
        ("power-full.wav", 0.68, False, power_full, "rising power-ready chime"),
        ("ko-sub.wav", 0.98, False, ko_sub, "KO sub-bass impact"),
    )
    print(f"Writing original 16-bit PCM at {SAMPLE_RATE} Hz to {OUTPUT_DIR}")
    for filename, seconds, loop, generator, purpose in jobs:
        path = OUTPUT_DIR / filename
        write_wav(path, finish(generator(), loop=loop))
        stats = verify(path, seconds, loop)
        print(
            f"{filename:24s} {stats['seconds']:6.3f}s  "
            f"peak={stats['peak']:.4f}  dc={stats['dc']:+.7f}  "
            f"edges={stats['first']}/{stats['last']}  {purpose}"
        )
    stages = ("underground", "saint-maurice", "cloud")
    for stage in stages:
        path = OUTPUT_DIR / f"bgm-{stage}-combat.wav"
        left, right = combat_stem(stage)
        peak = max(max(map(abs, left)), max(map(abs, right)))
        write_wav(path, finish(left, True, peak), finish(right, True, peak))
        stats = verify(path, 16.0, True, channels=2)
        print(f"{path.name:32s} stereo combat stem  peak={stats['peak']:.4f}")
    print(f"Verified {len(jobs) + len(stages)} WAV files.")


if __name__ == "__main__":
    main()
