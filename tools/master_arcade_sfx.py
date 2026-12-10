#!/usr/bin/env python3
"""Master crisp, flashy arcade/anime 48 kHz SFX and announcer cues for DollFight.

Combines CC0/CC-BY real Foley & impact libraries (Kenney + OpenGameArt) with
studio-grade EQ, velvet-noise stereo reverb, dynamics, and exact onset trimming.

Run with uv (offline once cached):
    uv run --no-project --with soundfile --with scipy --with av --with numpy \
        python tools/master_arcade_sfx.py --packs-dir <path-to-audio_packs>
"""

from __future__ import annotations

import argparse
import math
import wave
from pathlib import Path

import av
import numpy as np
import soundfile as sf
from scipy import signal

RATE = 48_000
ROOT = Path(__file__).resolve().parents[1]
OUTPUT_DIR = ROOT / "unity" / "Assets" / "Resources" / "DollFight" / "Audio"


def load_audio(path: Path, target_sr: int = RATE) -> np.ndarray:
    """Decode WAV/OGG/FLAC/MP3 into float64 stereo array [N, 2] at target_sr."""
    if path.suffix.lower() == ".mp3":
        container = av.open(str(path))
        stream = container.streams.audio[0]
        src_sr = stream.rate
        chunks = []
        for frame in container.decode(stream):
            arr = frame.to_ndarray()
            if arr.ndim == 1:
                arr = arr[None, :]
            if arr.shape[0] > 2 and arr.shape[1] <= 2:
                arr = arr.T
            if arr.dtype == np.int16:
                arr = arr.astype(np.float64) / 32768.0
            elif arr.dtype == np.int32:
                arr = arr.astype(np.float64) / 2147483648.0
            else:
                arr = arr.astype(np.float64)
            chunks.append(arr.T)
        container.close()
        data = np.vstack(chunks)
    else:
        data, src_sr = sf.read(str(path), dtype="float64", always_2d=True)

    if data.shape[1] == 1:
        data = np.repeat(data, 2, axis=1)
    elif data.shape[1] > 2:
        data = data[:, :2]

    if src_sr != target_sr:
        g = math.gcd(target_sr, src_sr)
        up, down = target_sr // g, src_sr // g
        data = np.column_stack(
            [signal.resample_poly(data[:, c], up, down) for c in range(2)]
        )
    return np.ascontiguousarray(data, dtype=np.float64)


def pitch_shift_speed(x: np.ndarray, ratio: float) -> np.ndarray:
    """Clean varispeed pitch shift (ratio > 1 = higher & snappier)."""
    if abs(ratio - 1.0) < 1e-4:
        return x.copy()
    new_len = max(16, round(len(x) / ratio))
    idx = np.linspace(0.0, len(x) - 1, new_len)
    return np.column_stack([np.interp(idx, np.arange(len(x)), x[:, c]) for c in range(2)])


def trim_onset(x: np.ndarray, thresh_db: float = -34.0, pre_ms: float = 0.8) -> np.ndarray:
    """Trim leading silence for zero-latency combat trigger feel."""
    mono = np.max(np.abs(x), axis=1)
    peak = float(np.max(mono))
    if peak < 1e-9:
        return x
    thresh = peak * (10.0 ** (thresh_db / 20.0))
    hits = np.where(mono >= thresh)[0]
    if len(hits) == 0:
        return x
    start = max(0, int(hits[0]) - round(pre_ms * RATE / 1000.0))
    trimmed = x[start:].copy()
    fade = min(round(0.0006 * RATE), len(trimmed))
    if fade > 1:
        trimmed[:fade] *= np.linspace(0.0, 1.0, fade)[:, None]
    return trimmed


def trim_silence_both(
    x: np.ndarray,
    lead_db: float = -36.0,
    tail_db: float = -46.0,
    pre_ms: float = 4.0,
    post_ms: float = 30.0,
) -> np.ndarray:
    mono = np.max(np.abs(x), axis=1)
    peak = float(np.max(mono))
    if peak < 1e-9:
        return x
    lead = np.where(mono >= peak * (10.0 ** (lead_db / 20.0)))[0]
    tail = np.where(mono >= peak * (10.0 ** (tail_db / 20.0)))[0]
    if len(lead) == 0 or len(tail) == 0:
        return x
    s = max(0, int(lead[0]) - round(pre_ms * RATE / 1000.0))
    e = min(len(x), int(tail[-1]) + round(post_ms * RATE / 1000.0))
    return x[s:e].copy()


def biquad_sos(kind: str, freq: float, gain_db: float = 0.0, q: float = 0.707) -> np.ndarray:
    """Audio EQ Cookbook biquad returned as SOS [1, 6]."""
    w0 = 2.0 * math.pi * freq / RATE
    cos_w = math.cos(w0)
    sin_w = math.sin(w0)
    A = 10.0 ** (gain_db / 40.0)
    alpha = sin_w / (2.0 * q)
    if kind == "peaking":
        b0 = 1.0 + alpha * A
        b1 = -2.0 * cos_w
        b2 = 1.0 - alpha * A
        a0 = 1.0 + alpha / A
        a1 = -2.0 * cos_w
        a2 = 1.0 - alpha / A
    elif kind == "highshelf":
        sq = 2.0 * math.sqrt(A) * alpha
        b0 = A * ((A + 1) + (A - 1) * cos_w + sq)
        b1 = -2 * A * ((A - 1) + (A + 1) * cos_w)
        b2 = A * ((A + 1) + (A - 1) * cos_w - sq)
        a0 = (A + 1) - (A - 1) * cos_w + sq
        a1 = 2 * ((A - 1) - (A + 1) * cos_w)
        a2 = (A + 1) - (A - 1) * cos_w - sq
    elif kind == "lowshelf":
        sq = 2.0 * math.sqrt(A) * alpha
        b0 = A * ((A + 1) - (A - 1) * cos_w + sq)
        b1 = 2 * A * ((A - 1) - (A + 1) * cos_w)
        b2 = A * ((A + 1) - (A - 1) * cos_w - sq)
        a0 = (A + 1) + (A - 1) * cos_w + sq
        a1 = -2 * ((A - 1) + (A + 1) * cos_w)
        a2 = (A + 1) + (A - 1) * cos_w - sq
    elif kind == "hp":
        b0 = (1.0 + cos_w) / 2.0
        b1 = -(1.0 + cos_w)
        b2 = (1.0 + cos_w) / 2.0
        a0 = 1.0 + alpha
        a1 = -2.0 * cos_w
        a2 = 1.0 - alpha
    elif kind == "lp":
        b0 = (1.0 - cos_w) / 2.0
        b1 = 1.0 - cos_w
        b2 = (1.0 - cos_w) / 2.0
        a0 = 1.0 + alpha
        a1 = -2.0 * cos_w
        a2 = 1.0 - alpha
    else:
        raise ValueError(kind)
    return np.array([[b0 / a0, b1 / a0, b2 / a0, 1.0, a1 / a0, a2 / a0]], dtype=np.float64)


def apply_eq(x: np.ndarray, stages: list[np.ndarray]) -> np.ndarray:
    sos = np.vstack(stages)
    return np.column_stack([signal.sosfilt(sos, x[:, c]) for c in range(2)])


def stereo_reverb(
    x: np.ndarray,
    rt60: float = 0.28,
    wet: float = 0.16,
    predelay_ms: float = 9.0,
    damp_hz: float = 7500.0,
    seed: int = 101,
) -> np.ndarray:
    """Lush decorrelated stereo velvet-noise reverb (no metallic ringing)."""
    if wet <= 0.0:
        return x.copy()
    rng = np.random.default_rng(seed)
    ir_len = round(rt60 * 1.15 * RATE)
    pre = round(predelay_ms * RATE / 1000.0)
    ir = np.zeros((ir_len + pre, 2), dtype=np.float64)
    grid = 28  # ~1700 impulses/sec velvet density
    t_arr = np.arange(ir_len) / RATE
    decay = np.exp(-6.907755 * t_arr / max(rt60, 0.05))
    # Gentle attack into reverb bloom so dry transient stays razor-sharp
    bloom = np.minimum(1.0, t_arr / 0.012)
    env = decay * bloom
    for ch in range(2):
        for pos in range(0, ir_len - grid, grid):
            idx = pos + int(rng.integers(0, grid))
            sign = 1.0 if rng.random() > 0.5 else -1.0
            ir[pre + idx, ch] = sign * env[idx]
    lp = biquad_sos("lp", damp_hz, q=0.7)
    hp = biquad_sos("hp", 180.0, q=0.7)
    ir = apply_eq(ir, [hp, lp])
    ir /= np.sqrt(np.mean(np.sum(ir**2, axis=0)) + 1e-12) * 1.35

    out_len = len(x) + round(rt60 * 0.85 * RATE)
    padded = np.zeros((out_len, 2), dtype=np.float64)
    padded[: len(x)] = x
    wet_sig = np.column_stack(
        [signal.fftconvolve(x[:, c], ir[:, c], mode="full")[:out_len] for c in range(2)]
    )
    return padded + wet * wet_sig


def widen_stereo(x: np.ndarray, amount: float = 0.25, haas_ms: float = 0.65) -> np.ndarray:
    """Subtle stereo polish for crisp anime arcade breadth."""
    mid = 0.5 * (x[:, 0] + x[:, 1])
    side = 0.5 * (x[:, 0] - x[:, 1])
    side *= 1.0 + amount
    y = np.column_stack([mid + side, mid - side])
    shift = round(haas_ms * RATE / 1000.0)
    if shift > 0 and len(y) > shift * 2:
        # Blend subtle high-frequency Haas decorrelation so mono compatibility stays clean
        hi = apply_eq(y, [biquad_sos("hp", 2200.0)])
        y[shift:, 1] += 0.14 * hi[:-shift, 1]
    return y


def soft_limit(x: np.ndarray, drive: float = 1.15, ceiling: float = 0.87) -> np.ndarray:
    """DC removal, punchy soft saturation, exact peak normalization, zero edges."""
    x = x - np.mean(x, axis=0, keepdims=True)
    peak = float(np.max(np.abs(x)))
    if peak < 1e-9:
        return x
    x = x / peak
    x = np.tanh(x * drive) / math.tanh(drive)
    peak2 = float(np.max(np.abs(x)))
    x = x * (ceiling / max(peak2, 1e-9))
    fade_in = min(round(0.0005 * RATE), len(x))
    fade_out = min(round(0.012 * RATE), len(x))
    if fade_in > 1:
        x[:fade_in] *= np.linspace(0.0, 1.0, fade_in)[:, None]
    if fade_out > 1:
        x[-fade_out:] *= np.linspace(1.0, 0.0, fade_out)[:, None]
    x = x - np.mean(x, axis=0, keepdims=True)
    x[0] = 0.0
    x[-1] = 0.0
    return np.clip(x, -0.94, 0.94)


def compress_vocal(x: np.ndarray, thresh: float = 0.24, ratio: float = 3.2) -> np.ndarray:
    """Smooth RMS vocal compressor for crisp arcade announcer punch."""
    mono = np.mean(np.abs(x), axis=1)
    # 12ms smoothing envelope
    win = max(1, round(0.012 * RATE))
    env = np.sqrt(np.convolve(mono**2, np.ones(win) / win, mode="same") + 1e-12)
    gain = np.ones_like(env)
    over = env > thresh
    gain[over] = (thresh * (env[over] / thresh) ** (1.0 / ratio)) / env[over]
    # Smooth gain curve
    gwin = max(1, round(0.008 * RATE))
    gain = np.convolve(gain, np.ones(gwin) / gwin, mode="same")
    return x * gain[:, None]


def mix_at(canvas: np.ndarray, src: np.ndarray, start_s: float, gain: float = 1.0, pan: float = 0.0) -> None:
    s = round(start_s * RATE)
    if s >= len(canvas):
        return
    if s < 0:
        src = src[-s:]
        s = 0
    n = min(len(src), len(canvas) - s)
    if n <= 0:
        return
    ang = (pan + 1.0) * math.pi / 4.0
    l_g = math.cos(ang) * math.sqrt(2.0)
    r_g = math.sin(ang) * math.sqrt(2.0)
    canvas[s : s + n, 0] += src[:n, 0] * gain * l_g
    canvas[s : s + n, 1] += src[:n, 1] * gain * r_g


def norm_peak(x: np.ndarray) -> np.ndarray:
    p = float(np.max(np.abs(x)))
    return x / p if p > 1e-9 else x


def sub_punch(duration: float, f_start: float, f_end: float, decay_s: float) -> np.ndarray:
    t = np.arange(round(duration * RATE)) / RATE
    freq = f_end + (f_start - f_end) * np.exp(-t / 0.028)
    phase = 2.0 * math.pi * np.cumsum(freq) / RATE
    env = np.minimum(1.0, t / 0.0018) * np.exp(-t / decay_s)
    sig = np.sin(phase) * env
    return np.column_stack([sig, sig])


def crystal_chime(
    duration: float,
    freqs: list[float],
    decay_s: float = 0.22,
    attack_s: float = 0.002,
    detune: float = 0.0035,
) -> np.ndarray:
    """Bright anime crystalline harmonic bell shimmer (stereo detuned)."""
    t = np.arange(round(duration * RATE)) / RATE
    out = np.zeros((len(t), 2), dtype=np.float64)
    partials = ((1.0, 1.0, 1.0), (2.0, 0.36, 1.4), (3.005, 0.18, 2.0), (4.01, 0.08, 2.8))
    for i, f in enumerate(freqs):
        for mult, amp, dmul in partials:
            env = np.minimum(1.0, t / attack_s) * np.exp(-t / (decay_s / dmul))
            fl = f * mult * (1.0 - detune * (0.5 + 0.3 * (i % 2)))
            fr = f * mult * (1.0 + detune * (0.5 + 0.3 * (i % 2)))
            out[:, 0] += amp * env * np.sin(2.0 * math.pi * fl * t)
            out[:, 1] += amp * env * np.sin(2.0 * math.pi * fr * t)
    return norm_peak(out)


def write_wav_file(path: Path, data: np.ndarray, mono: bool = False) -> dict[str, float]:
    if mono:
        m = np.mean(data, axis=1) if data.ndim == 2 else data
        m = m - np.mean(m)
        m[0] = 0.0
        m[-1] = 0.0
        pcm = np.clip(np.round(m * 32767.0), -32768, 32767).astype("<i2")
        ch = 1
        peak = float(np.max(np.abs(m)))
        rms = float(np.sqrt(np.mean(m**2)))
    else:
        pcm = np.clip(np.round(data * 32767.0), -32768, 32767).astype("<i2")
        ch = 2
        peak = float(np.max(np.abs(data)))
        rms = float(np.sqrt(np.mean(data**2)))
    with wave.open(str(path), "wb") as wf:
        wf.setnchannels(ch)
        wf.setsampwidth(2)
        wf.setframerate(RATE)
        wf.writeframes(pcm.tobytes())
    return {"dur": len(data) / RATE, "peak": peak, "rms": rms, "ch": ch}


def build_all(packs: Path, neural_dir: Path) -> None:
    OUTPUT_DIR.mkdir(parents=True, exist_ok=True)
    k_imp = packs / "kenney-impact-sounds" / "Audio"
    k_ui = packs / "kenney-interface-sounds" / "Audio"
    k_sci = packs / "kenney-sci-fi-sounds" / "Audio"
    oga_hits = packs / "oga-37-hitspunches" / "hits"
    oga_swish = packs / "oga-swishes" / "swishes" / "swishes"
    oga_ann = packs / "oga-fighter-announcer" / "FX"

    report: list[tuple[str, dict[str, float]]] = []

    def emit(name: str, sig: np.ndarray, mono: bool = False, drive: float = 1.15, ceil: float = 0.87) -> None:
        final = soft_limit(sig, drive=drive, ceiling=ceil)
        stats = write_wav_file(OUTPUT_DIR / name, final, mono=mono)
        report.append((name, stats))

    # ------------------------------------------------------------------
    # 1. LIGHT HITS (4 variations): crisp anime snap + real punch body
    # ------------------------------------------------------------------
    light_pairs = [
        ("impactPunch_medium_000.ogg", "hit10.mp3.flac", "impactGeneric_light_000.ogg", 1.06),
        ("impactPunch_medium_001.ogg", "hit06.mp3.flac", "impactGeneric_light_001.ogg", 1.02),
        ("impactPunch_medium_002.ogg", "hit15.mp3.flac", "impactGeneric_light_002.ogg", 1.08),
        ("impactPunch_medium_003.ogg", "hit12.mp3.flac", "impactGeneric_light_003.ogg", 1.04),
    ]
    for i, (kp, oh, snap_f, spd) in enumerate(light_pairs, 1):
        c = np.zeros((round(0.24 * RATE), 2))
        punch = norm_peak(trim_onset(pitch_shift_speed(load_audio(k_imp / kp), spd)))
        smack = norm_peak(trim_onset(pitch_shift_speed(load_audio(oga_hits / oh), spd * 1.04)))
        snap = norm_peak(trim_onset(pitch_shift_speed(load_audio(k_imp / snap_f), 1.24)))
        snap = apply_eq(snap, [biquad_sos("hp", 2400.0), biquad_sos("highshelf", 5500.0, 4.0)])
        mix_at(c, punch, 0.0, 0.72)
        mix_at(c, smack, 0.0, 0.68)
        mix_at(c, snap, 0.0, 0.30)
        mix_at(c, sub_punch(0.09, 135.0, 62.0, 0.028), 0.0, 0.24)
        c = apply_eq(
            c,
            [
                biquad_sos("hp", 35.0),
                biquad_sos("peaking", 310.0, -2.5, 1.1),
                biquad_sos("highshelf", 4800.0, 3.8),
            ],
        )
        c = stereo_reverb(widen_stereo(c, 0.18), rt60=0.14, wet=0.09, predelay_ms=6.0, seed=10 + i)
        emit(f"sfx-hit-light-0{i}.wav", c[: round(0.26 * RATE)], drive=1.22, ceil=0.87)

    # ------------------------------------------------------------------
    # 2. HEAVY HITS / KICKS (4 variations): explosive arcade punch + sparkle crack
    # ------------------------------------------------------------------
    heavy_pairs = [
        ("impactPunch_heavy_001.ogg", "hit21.mp3.flac", "explosionCrunch_000.ogg", 0.98),
        ("impactPunch_heavy_000.ogg", "hit24.mp3.flac", "explosionCrunch_001.ogg", 1.02),
        ("impactPunch_heavy_002.ogg", "hit22.mp3.flac", "explosionCrunch_002.ogg", 0.95),
        ("impactPunch_heavy_003.ogg", "hit02.mp3.flac", "explosionCrunch_003.ogg", 1.00),
    ]
    for i, (kp, oh, cr_f, spd) in enumerate(heavy_pairs, 1):
        c = np.zeros((round(0.36 * RATE), 2))
        punch = norm_peak(trim_onset(pitch_shift_speed(load_audio(k_imp / kp), spd)))
        meat = norm_peak(trim_onset(pitch_shift_speed(load_audio(oga_hits / oh), spd)))
        crack = norm_peak(trim_onset(load_audio(k_sci / cr_f)))[: round(0.075 * RATE)]
        crack *= np.exp(-np.arange(len(crack)) / (0.022 * RATE))[:, None]
        crack = apply_eq(crack, [biquad_sos("hp", 1800.0), biquad_sos("highshelf", 5500.0, 4.5)])
        mix_at(c, punch, 0.0, 0.78)
        mix_at(c, meat, 0.0, 0.64)
        mix_at(c, crack, 0.0, 0.34)
        mix_at(c, sub_punch(0.18, 120.0, 40.0, 0.068), 0.0, 0.56)
        c = apply_eq(
            c,
            [
                biquad_sos("hp", 28.0),
                biquad_sos("peaking", 78.0, 2.4, 0.9),
                biquad_sos("peaking", 300.0, -2.8, 1.0),
                biquad_sos("highshelf", 5200.0, 4.0),
            ],
        )
        c = stereo_reverb(widen_stereo(c, 0.25), rt60=0.22, wet=0.13, predelay_ms=8.0, seed=20 + i)
        emit(f"sfx-hit-heavy-0{i}.wav", c[: round(0.40 * RATE)], drive=1.32, ceil=0.88)

    # ------------------------------------------------------------------
    # 3. CRITICAL / HEAVY PUNISH FLASH ACCENT (2 variations)
    # ------------------------------------------------------------------
    for i, (las, gls, expf) in enumerate(
        [
            ("laserSmall_000.ogg", "glass_001.ogg", "explosionCrunch_004.ogg"),
            ("laserSmall_002.ogg", "glass_004.ogg", "explosionCrunch_001.ogg"),
        ],
        1,
    ):
        c = np.zeros((round(0.42 * RATE), 2))
        zap = norm_peak(trim_onset(pitch_shift_speed(load_audio(k_sci / las), 1.35)))[: round(0.16 * RATE)]
        zap = apply_eq(zap, [biquad_sos("hp", 1400.0)])
        glass = norm_peak(trim_onset(pitch_shift_speed(load_audio(k_ui / gls), 1.25)))
        boom = norm_peak(trim_onset(load_audio(k_sci / expf)))[: round(0.24 * RATE)]
        boom *= np.exp(-np.arange(len(boom)) / (0.095 * RATE))[:, None]
        mix_at(c, boom, 0.0, 0.50)
        mix_at(c, zap, 0.0, 0.36)
        mix_at(c, glass, 0.004, 0.52)
        mix_at(c, crystal_chime(0.35, [1174.66, 1760.0, 2349.32], decay_s=0.14), 0.003, 0.28)
        mix_at(c, sub_punch(0.24, 96.0, 34.0, 0.095), 0.0, 0.55)
        c = stereo_reverb(widen_stereo(c, 0.35), rt60=0.30, wet=0.20, predelay_ms=10.0, seed=30 + i)
        emit(f"sfx-crit-flash-0{i}.wav", c[: round(0.48 * RATE)], drive=1.25, ceil=0.87)

    # ------------------------------------------------------------------
    # 4. WALL SPLAT (2 variations)
    # ------------------------------------------------------------------
    for i, (plk, mn, ex) in enumerate(
        [
            ("impactPlank_medium_000.ogg", "impactMining_000.ogg", "lowFrequency_explosion_000.ogg"),
            ("impactPlank_medium_002.ogg", "impactMining_002.ogg", "lowFrequency_explosion_001.ogg"),
        ],
        1,
    ):
        c = np.zeros((round(0.44 * RATE), 2))
        slam = norm_peak(trim_onset(load_audio(k_imp / plk)))
        rock = norm_peak(trim_onset(load_audio(k_imp / mn)))
        lowb = norm_peak(trim_onset(load_audio(k_sci / ex)))[: round(0.32 * RATE)]
        lowb *= np.exp(-np.arange(len(lowb)) / (0.12 * RATE))[:, None]
        mix_at(c, slam, 0.0, 0.72)
        mix_at(c, rock, 0.008, 0.55, pan=0.2 if i == 1 else -0.2)
        mix_at(c, lowb, 0.0, 0.62)
        c = apply_eq(c, [biquad_sos("hp", 30.0), biquad_sos("peaking", 72.0, 3.0), biquad_sos("highshelf", 4500.0, 2.5)])
        c = stereo_reverb(widen_stereo(c, 0.28), rt60=0.28, wet=0.17, seed=40 + i)
        emit(f"sfx-wall-splat-0{i}.wav", c[: round(0.48 * RATE)], drive=1.25, ceil=0.87)

    # ------------------------------------------------------------------
    # 5. GUARD / BLOCK (4 variations): crisp anime energy-barrier tink
    # ------------------------------------------------------------------
    for i in range(4):
        c = np.zeros((round(0.24 * RATE), 2))
        met = norm_peak(trim_onset(pitch_shift_speed(load_audio(k_imp / f"impactMetal_light_00{i}.ogg"), 1.08)))
        gls = norm_peak(trim_onset(pitch_shift_speed(load_audio(k_imp / f"impactGlass_light_00{i}.ogg"), 1.18)))
        mix_at(c, met, 0.0, 0.78)
        mix_at(c, gls, 0.0, 0.34)
        mix_at(c, sub_punch(0.06, 170.0, 95.0, 0.020), 0.0, 0.22)
        c = apply_eq(
            c,
            [
                biquad_sos("hp", 95.0),
                biquad_sos("peaking", 2800.0, 2.5, 1.2),
                biquad_sos("highshelf", 6000.0, 3.5),
            ],
        )
        c = stereo_reverb(widen_stereo(c, 0.24), rt60=0.16, wet=0.12, predelay_ms=5.0, seed=50 + i)
        emit(f"sfx-block-0{i + 1}.wav", c[: round(0.26 * RATE)], drive=1.12, ceil=0.85)

    # ------------------------------------------------------------------
    # 6. PARRY / DEFLECT (4 variations): exhilarating SHING-KIIN! anime ring
    # ------------------------------------------------------------------
    parry_chords = [
        [1318.51, 1975.53, 2637.02],
        [1396.91, 2093.00, 2793.83],
        [1479.98, 2217.46, 2959.96],
        [1567.98, 2349.32, 3135.96],
    ]
    for i in range(4):
        c = np.zeros((round(0.50 * RATE), 2))
        bell = norm_peak(trim_onset(pitch_shift_speed(load_audio(k_imp / f"impactBell_heavy_00{i}.ogg"), 1.18)))
        glass = norm_peak(trim_onset(pitch_shift_speed(load_audio(k_ui / f"glass_00{i + 2}.ogg"), 1.32)))
        sw = norm_peak(trim_onset(pitch_shift_speed(load_audio(oga_swish / f"swish-{12 - (i % 2)}.wav"), 1.45)))
        mix_at(c, bell, 0.0, 0.78)
        mix_at(c, glass, 0.002, 0.56)
        mix_at(c, sw, 0.0, 0.24)
        mix_at(c, crystal_chime(0.45, parry_chords[i], decay_s=0.22), 0.002, 0.36)
        c = apply_eq(
            c,
            [
                biquad_sos("hp", 180.0),
                biquad_sos("peaking", 3600.0, 3.0, 1.0),
                biquad_sos("highshelf", 6500.0, 4.5),
            ],
        )
        c = stereo_reverb(widen_stereo(c, 0.42), rt60=0.38, wet=0.24, predelay_ms=10.0, seed=60 + i)
        emit(f"sfx-parry-0{i + 1}.wav", c[: round(0.56 * RATE)], drive=1.10, ceil=0.87)

    # ------------------------------------------------------------------
    # 7. CLASH (3 variations): dramatic steel-spark anime clash
    # ------------------------------------------------------------------
    for i in range(3):
        c = np.zeros((round(0.42 * RATE), 2))
        m1 = norm_peak(trim_onset(load_audio(k_imp / f"impactMetal_heavy_00{i}.ogg")))
        m2 = norm_peak(trim_onset(pitch_shift_speed(load_audio(k_sci / f"impactMetal_00{i}.ogg"), 1.12)))
        bell = norm_peak(trim_onset(pitch_shift_speed(load_audio(k_imp / "impactBell_heavy_004.ogg"), 1.35 + i * 0.05)))
        mix_at(c, m1, 0.0, 0.72, pan=-0.18)
        mix_at(c, m2, 0.005, 0.64, pan=0.18)
        mix_at(c, bell, 0.002, 0.46)
        mix_at(c, sub_punch(0.14, 110.0, 46.0, 0.055), 0.0, 0.38)
        c = apply_eq(c, [biquad_sos("hp", 40.0), biquad_sos("highshelf", 5200.0, 4.2)])
        c = stereo_reverb(widen_stereo(c, 0.36), rt60=0.30, wet=0.20, predelay_ms=8.0, seed=70 + i)
        emit(f"sfx-clash-0{i + 1}.wav", c[: round(0.46 * RATE)], drive=1.22, ceil=0.87)

    # ------------------------------------------------------------------
    # 8. GUARD BREAK (3 variations): dazzling wide crystal barrier shatter + bass drop
    # ------------------------------------------------------------------
    for i in range(3):
        c = np.zeros((round(0.62 * RATE), 2))
        gh = norm_peak(trim_onset(load_audio(k_imp / f"impactGlass_heavy_00{i}.ogg")))
        gm = norm_peak(trim_onset(pitch_shift_speed(load_audio(k_imp / f"impactGlass_medium_00{i + 1}.ogg"), 1.14)))
        gl = norm_peak(trim_onset(pitch_shift_speed(load_audio(k_imp / f"impactGlass_light_00{i + 2}.ogg"), 1.25)))
        boom = norm_peak(trim_onset(load_audio(k_sci / f"lowFrequency_explosion_00{i % 2}.ogg")))[: round(0.40 * RATE)]
        boom *= np.exp(-np.arange(len(boom)) / (0.14 * RATE))[:, None]
        mix_at(c, gh, 0.0, 0.82, pan=-0.22)
        mix_at(c, gm, 0.016, 0.62, pan=0.32)
        mix_at(c, gl, 0.042, 0.42, pan=-0.38)
        mix_at(c, boom, 0.0, 0.65)
        mix_at(c, sub_punch(0.32, 95.0, 32.0, 0.13), 0.0, 0.50)
        c = apply_eq(c, [biquad_sos("hp", 28.0), biquad_sos("highshelf", 5000.0, 4.5)])
        c = stereo_reverb(widen_stereo(c, 0.44), rt60=0.40, wet=0.22, predelay_ms=11.0, seed=80 + i)
        emit(f"sfx-guard-break-0{i + 1}.wav", c[: round(0.68 * RATE)], drive=1.24, ceil=0.88)

    # ------------------------------------------------------------------
    # 9. GLANCING / GRAZE (3 variations)
    # ------------------------------------------------------------------
    for i in range(3):
        c = np.zeros((round(0.18 * RATE), 2))
        g = norm_peak(trim_onset(pitch_shift_speed(load_audio(k_imp / f"impactGeneric_light_00{i}.ogg"), 1.20)))
        sw = norm_peak(trim_onset(pitch_shift_speed(load_audio(oga_swish / f"swish-{13 - i}.wav"), 1.35)))
        mix_at(c, g, 0.0, 0.68)
        mix_at(c, sw, 0.0, 0.35)
        c = apply_eq(c, [biquad_sos("hp", 240.0), biquad_sos("highshelf", 4500.0, 3.0)])
        c = stereo_reverb(widen_stereo(c, 0.16), rt60=0.12, wet=0.08, seed=90 + i)
        emit(f"sfx-glancing-0{i + 1}.wav", c[: round(0.20 * RATE)], drive=1.08, ceil=0.82)

    # ------------------------------------------------------------------
    # 10. PERFECT DODGE (3 variations): flashy anime flash-step chime
    # ------------------------------------------------------------------
    for i, (swf, maxf, chord) in enumerate(
        [
            ("swish-12.wav", "maximize_004.ogg", [987.77, 1479.98, 1975.53]),
            ("swish-13.wav", "maximize_006.ogg", [1046.50, 1567.98, 2093.00]),
            ("swish-2.wav", "maximize_008.ogg", [1174.66, 1760.00, 2349.32]),
        ],
        1,
    ):
        c = np.zeros((round(0.36 * RATE), 2))
        sw = norm_peak(trim_onset(pitch_shift_speed(load_audio(oga_swish / swf), 1.28)))
        mx = norm_peak(trim_onset(pitch_shift_speed(load_audio(k_ui / maxf), 1.30)))
        mix_at(c, sw, 0.0, 0.72)
        mix_at(c, mx, 0.012, 0.44)
        mix_at(c, crystal_chime(0.30, chord, decay_s=0.12, attack_s=0.004), 0.016, 0.30)
        c = apply_eq(c, [biquad_sos("hp", 260.0), biquad_sos("highshelf", 5200.0, 4.5)])
        c = stereo_reverb(widen_stereo(c, 0.40), rt60=0.28, wet=0.20, predelay_ms=7.0, seed=100 + i)
        emit(f"sfx-dodge-0{i}.wav", c[: round(0.40 * RATE)], drive=1.08, ceil=0.85)

    # ------------------------------------------------------------------
    # 11. ATTACK WHOOSH POOLS (48 kHz stereo real Foley swishes)
    # ------------------------------------------------------------------
    light_swishes = [
        ("whoosh-light.wav", "swish-12.wav", 1.18),
        ("whoosh-light-02.wav", "swish-13.wav", 1.12),
        ("whoosh-light-03.wav", "swish-2.wav", 1.15),
        ("whoosh-light-04.wav", "swish-1.wav", 1.22),
    ]
    for idx, (out_name, src_name, spd) in enumerate(light_swishes):
        sw = norm_peak(trim_onset(pitch_shift_speed(load_audio(oga_swish / src_name), spd), thresh_db=-38.0, pre_ms=2.0))
        sw = apply_eq(sw, [biquad_sos("hp", 220.0), biquad_sos("highshelf", 4800.0, 3.8)])
        sw = stereo_reverb(widen_stereo(sw, 0.25), rt60=0.12, wet=0.08, seed=110 + idx)
        emit(out_name, sw[: round(0.22 * RATE)], drive=1.06, ceil=0.84)

    heavy_swishes = [
        ("whoosh-heavy.wav", "swish-7.wav", 0.96),
        ("whoosh-heavy-02.wav", "swish-8.wav", 0.94),
        ("whoosh-heavy-03.wav", "swish-9.wav", 0.98),
    ]
    for idx, (out_name, src_name, spd) in enumerate(heavy_swishes):
        sw = norm_peak(trim_onset(pitch_shift_speed(load_audio(oga_swish / src_name), spd), thresh_db=-38.0, pre_ms=2.0))
        sw = apply_eq(
            sw,
            [
                biquad_sos("hp", 95.0),
                biquad_sos("peaking", 220.0, 2.5, 0.9),
                biquad_sos("highshelf", 4500.0, 3.5),
            ],
        )
        sw = stereo_reverb(widen_stereo(sw, 0.30), rt60=0.18, wet=0.11, seed=120 + idx)
        emit(out_name, sw[: round(0.32 * RATE)], drive=1.10, ceil=0.86)

    # ------------------------------------------------------------------
    # 12. UI & ARCADE STINGERS (48 kHz stereo — crisp flashy anime!)
    # ------------------------------------------------------------------
    # ui-move.wav: ultra-crisp glassy anime cursor click
    c = np.zeros((round(0.11 * RATE), 2))
    tk = norm_peak(trim_onset(pitch_shift_speed(load_audio(k_ui / "tick_001.ogg"), 1.25)))
    gl = norm_peak(trim_onset(pitch_shift_speed(load_audio(k_ui / "glass_001.ogg"), 1.38)))
    mix_at(c, tk, 0.0, 0.58)
    mix_at(c, gl, 0.002, 0.52)
    mix_at(c, crystal_chime(0.08, [1318.51, 1975.53], decay_s=0.028), 0.0, 0.16)
    c = apply_eq(c, [biquad_sos("hp", 350.0), biquad_sos("highshelf", 5500.0, 3.5)])
    emit("ui-move.wav", c, drive=1.04, ceil=0.82)

    # ui-confirm.wav: sparkling anime confirm lock-in
    c = np.zeros((round(0.30 * RATE), 2))
    cf = norm_peak(trim_onset(pitch_shift_speed(load_audio(k_ui / "confirmation_002.ogg"), 1.12)))
    gl = norm_peak(trim_onset(pitch_shift_speed(load_audio(k_ui / "glass_004.ogg"), 1.22)))
    mix_at(c, cf, 0.0, 0.58)
    mix_at(c, gl, 0.0, 0.45)
    mix_at(c, crystal_chime(0.24, [659.25, 987.77, 1318.51], decay_s=0.10), 0.005, 0.24)
    mix_at(c, crystal_chime(0.22, [987.77, 1318.51, 1975.53], decay_s=0.11), 0.068, 0.28)
    c = apply_eq(c, [biquad_sos("hp", 180.0), biquad_sos("highshelf", 5200.0, 4.0)])
    c = stereo_reverb(widen_stereo(c, 0.32), rt60=0.22, wet=0.16, predelay_ms=6.0, seed=131)
    emit("ui-confirm.wav", c[: round(0.34 * RATE)], drive=1.06, ceil=0.85)

    # power-full.wav: flashy anime MAX-GAUGE fanfare
    c = np.zeros((round(0.76 * RATE), 2))
    sw = norm_peak(trim_onset(pitch_shift_speed(load_audio(oga_swish / "swish-13.wav"), 1.10)))
    mx = norm_peak(trim_onset(pitch_shift_speed(load_audio(k_ui / "maximize_006.ogg"), 1.15)))
    gl = norm_peak(trim_onset(pitch_shift_speed(load_audio(k_ui / "glass_006.ogg"), 1.15)))
    mix_at(c, sw, 0.0, 0.34)
    mix_at(c, mx, 0.02, 0.44)
    for step_t, f_list, pan in [
        (0.00, [587.33, 880.00], -0.25),
        (0.075, [739.99, 1108.73], 0.25),
        (0.150, [880.00, 1318.51], -0.20),
        (0.230, [1174.66, 1760.00, 2349.32], 0.0),
    ]:
        mix_at(c, crystal_chime(0.45, f_list, decay_s=0.19), step_t, 0.34, pan=pan)
    mix_at(c, gl, 0.230, 0.46)
    c = apply_eq(c, [biquad_sos("hp", 140.0), biquad_sos("highshelf", 5500.0, 4.5)])
    c = stereo_reverb(widen_stereo(c, 0.42), rt60=0.42, wet=0.24, predelay_ms=12.0, seed=132)
    emit("power-full.wav", c[: round(0.84 * RATE)], drive=1.08, ceil=0.86)

    # ready.wav: crisp arcade 3-beat tension pulse
    c = np.zeros((round(0.62 * RATE), 2))
    pl = norm_peak(trim_onset(load_audio(k_imp / "impactPlate_medium_001.ogg")))
    for idx, (at, f) in enumerate([(0.0, 440.0), (0.20, 493.88), (0.40, 587.33)]):
        mix_at(c, sub_punch(0.15, 135.0, 56.0, 0.055), at, 0.55 + 0.08 * idx)
        mix_at(c, pitch_shift_speed(pl, 1.0 + 0.09 * idx), at, 0.42)
        mix_at(c, crystal_chime(0.18, [f, f * 1.5], decay_s=0.075), at, 0.18)
    c = apply_eq(c, [biquad_sos("hp", 35.0), biquad_sos("highshelf", 5000.0, 3.5)])
    c = stereo_reverb(widen_stereo(c, 0.26), rt60=0.22, wet=0.14, seed=133)
    emit("ready.wav", c[: round(0.66 * RATE)], drive=1.18, ceil=0.86)

    # fight.wav: explosive arcade FIGHT impact
    c = np.zeros((round(0.72 * RATE), 2))
    hp = norm_peak(trim_onset(load_audio(k_imp / "impactPunch_heavy_004.ogg")))
    bl = norm_peak(trim_onset(pitch_shift_speed(load_audio(k_imp / "impactBell_heavy_001.ogg"), 1.08)))
    bm = norm_peak(trim_onset(load_audio(k_sci / "lowFrequency_explosion_000.ogg")))[: round(0.45 * RATE)]
    bm *= np.exp(-np.arange(len(bm)) / (0.17 * RATE))[:, None]
    sw = norm_peak(trim_onset(load_audio(oga_swish / "swish-8.wav")))
    mix_at(c, hp, 0.0, 0.72)
    mix_at(c, bl, 0.004, 0.55)
    mix_at(c, bm, 0.0, 0.65)
    mix_at(c, sw, 0.0, 0.35)
    mix_at(c, sub_punch(0.32, 110.0, 38.0, 0.13), 0.0, 0.60)
    mix_at(c, crystal_chime(0.55, [587.33, 880.0, 1174.66], decay_s=0.22), 0.005, 0.24)
    c = apply_eq(c, [biquad_sos("hp", 28.0), biquad_sos("peaking", 72.0, 2.5), biquad_sos("highshelf", 5200.0, 4.0)])
    c = stereo_reverb(widen_stereo(c, 0.36), rt60=0.34, wet=0.18, predelay_ms=10.0, seed=134)
    emit("fight.wav", c[: round(0.78 * RATE)], drive=1.24, ceil=0.88)

    # ko-sub.wav: dramatic anime K.O. bass drop + crystal shockwave
    c = np.zeros((round(1.00 * RATE), 2))
    bm = norm_peak(trim_onset(load_audio(k_sci / "lowFrequency_explosion_001.ogg")))[: round(0.75 * RATE)]
    bm *= np.exp(-np.arange(len(bm)) / (0.28 * RATE))[:, None]
    gl = norm_peak(trim_onset(load_audio(k_imp / "impactGlass_heavy_003.ogg")))
    ex = norm_peak(trim_onset(load_audio(k_sci / "explosionCrunch_000.ogg")))[: round(0.30 * RATE)]
    ex *= np.exp(-np.arange(len(ex)) / (0.095 * RATE))[:, None]
    mix_at(c, sub_punch(0.95, 86.0, 28.0, 0.32), 0.0, 0.85)
    mix_at(c, bm, 0.0, 0.65)
    mix_at(c, ex, 0.0, 0.42)
    mix_at(c, gl, 0.008, 0.44, pan=0.15)
    c = apply_eq(c, [biquad_sos("hp", 24.0), biquad_sos("peaking", 54.0, 3.0), biquad_sos("highshelf", 5000.0, 3.5)])
    c = stereo_reverb(widen_stereo(c, 0.40), rt60=0.45, wet=0.20, predelay_ms=14.0, seed=135)
    emit("ko-sub.wav", c[: round(1.05 * RATE)], drive=1.28, ceil=0.88)

    # ------------------------------------------------------------------
    # 13. ANNOUNCER COMPLETION (48 kHz MONO, strictly 0.2s..1.5s)
    # ------------------------------------------------------------------
    # 13a. Real Alba MacKenna FX/Ready.wav and FX/Fight.wav
    for out_name, src_name in [("announcer-ready.wav", "Ready.wav"), ("announcer-fight.wav", "Fight.wav")]:
        v = trim_silence_both(load_audio(oga_ann / src_name), lead_db=-34.0, tail_db=-44.0, pre_ms=4.0, post_ms=35.0)
        v = apply_eq(v, [biquad_sos("hp", 100.0), biquad_sos("highshelf", 6000.0, 2.0)])
        v = compress_vocal(v, thresh=0.22, ratio=2.6)
        emit(out_name, v[: round(1.42 * RATE)], mono=True, drive=1.12, ceil=0.87)

    # 13b. Neural AriaNeural + matching arcade broadcast chain for the 4 cues not in Alba's pack
    for cue in ("counter", "guard-crush", "perfect", "ko"):
        mp3_path = neural_dir / f"{cue}.mp3"
        v = trim_silence_both(load_audio(mp3_path), lead_db=-36.0, tail_db=-46.0, pre_ms=4.0, post_ms=20.0)
        # Slight crisp arcade broadcast polish matching Alba's FX folder (~1.6kHz presence + bright arena room)
        v = apply_eq(
            v,
            [
                biquad_sos("hp", 115.0),
                biquad_sos("peaking", 280.0, -2.0, 1.0),
                biquad_sos("peaking", 3100.0, 3.2, 1.1),
                biquad_sos("highshelf", 6500.0, 3.5),
            ],
        )
        v = compress_vocal(v, thresh=0.20, ratio=3.4)
        v = stereo_reverb(v, rt60=0.28, wet=0.17, predelay_ms=14.0, damp_hz=5800.0, seed=140 + len(cue))
        v = trim_silence_both(v, lead_db=-38.0, tail_db=-46.0, pre_ms=4.0, post_ms=25.0)
        # Enforce DuelMusicTests length contract [0.2s, 1.5s]
        if len(v) > round(1.42 * RATE):
            v = v[: round(1.42 * RATE)]
        emit(f"announcer-{cue}.wav", v, mono=True, drive=1.18, ceil=0.87)

    # ------------------------------------------------------------------
    # 14. UPGRADED LIVE ULTIMATES (preserving exact impact timestamps!)
    #     Ember: 4.62s, main impact peak at 2.76s
    #     Stone: 4.80s, stomp at 1.00s, main slam impact at 2.96s
    # ------------------------------------------------------------------
    # ultimate-ember.wav
    ember = np.zeros((round(4.62 * RATE), 2))
    thr = norm_peak(load_audio(k_sci / "thrusterFire_000.ogg"))
    ff = norm_peak(load_audio(k_sci / "forceField_002.ogg"))
    # Swirls & anime crystalline charge-up (0.08s .. 2.70s)
    for t0, swf, pan, g in [
        (0.08, "swish-7.wav", -0.55, 0.36),
        (0.78, "swish-8.wav", 0.52, 0.44),
        (1.48, "swish-9.wav", -0.40, 0.48),
        (2.15, "swish-4.wav", 0.30, 0.54),
    ]:
        sw = norm_peak(trim_onset(load_audio(oga_swish / swf)))
        mix_at(ember, sw, t0, g, pan=pan)
    # Rising flame bed & crystalline power charge
    t_ch = np.arange(round(2.55 * RATE)) / RATE
    ch_env = (np.sin(np.pi * t_ch / 2.55) ** 1.4) * (0.35 + 0.65 * (t_ch / 2.55))
    thr_seg = np.resize(thr, (len(t_ch), 2)) * ch_env[:, None]
    mix_at(ember, apply_eq(thr_seg, [biquad_sos("hp", 140.0), biquad_sos("lp", 4200.0)]), 0.12, 0.28)
    ff_seg = np.resize(ff, (round(1.90 * RATE), 2)) * (np.sin(np.pi * np.arange(round(1.90 * RATE)) / (1.90 * RATE)) ** 1.3)[:, None]
    mix_at(ember, apply_eq(ff_seg, [biquad_sos("hp", 420.0)]), 0.55, 0.16)
    for step_t, f_list, pan in [
        (0.20, [587.33, 880.0], -0.4),
        (0.95, [739.99, 1108.73], 0.4),
        (1.75, [880.0, 1318.51, 1760.0], -0.2),
        (2.35, [1174.66, 1760.0, 2349.32], 0.15),
    ]:
        mix_at(ember, crystal_chime(0.65, f_list, decay_s=0.28, attack_s=0.012), step_t, 0.20, pan=pan)
    # Main ignition impact @ 2.76s
    mix_at(ember, sub_punch(0.85, 92.0, 30.0, 0.24), 2.76, 0.92)
    mix_at(ember, norm_peak(trim_onset(load_audio(k_sci / "lowFrequency_explosion_000.ogg"))), 2.76, 0.78)
    mix_at(ember, norm_peak(trim_onset(load_audio(k_sci / "explosionCrunch_000.ogg"))), 2.76, 0.64, pan=-0.12)
    mix_at(ember, norm_peak(trim_onset(load_audio(k_imp / "impactBell_heavy_002.ogg"))), 2.76, 0.38, pan=0.14)
    mix_at(ember, crystal_chime(1.10, [1174.66, 1760.0, 2349.32], decay_s=0.45), 2.765, 0.24)
    # Sparkling ember crackles (2.82s .. 4.15s)
    rng_e = np.random.default_rng(1662)
    for k in range(18):
        when = 2.82 + float(rng_e.random() ** 1.35) * 1.30
        sp = norm_peak(trim_onset(pitch_shift_speed(load_audio(k_imp / f"impactGlass_light_00{k % 5}.ogg"), 1.35 + rng_e.random() * 0.4)))
        mix_at(ember, sp, when, 0.18 * math.exp(-1.1 * (when - 2.82)), pan=float(rng_e.uniform(-0.85, 0.85)))
    ember = apply_eq(ember, [biquad_sos("hp", 26.0), biquad_sos("peaking", 64.0, 2.5), biquad_sos("highshelf", 5500.0, 3.8)])
    ember = stereo_reverb(ember, rt60=0.48, wet=0.18, predelay_ms=14.0, seed=1662)[: round(4.62 * RATE)]
    emit("ultimate-ember.wav", ember, drive=1.22, ceil=0.87)

    # ultimate-stone.wav
    stone = np.zeros((round(4.80 * RATE), 2))
    # Earth rumble wind-up
    eng = norm_peak(load_audio(k_sci / "spaceEngineLow_001.ogg"))
    t_ru = np.arange(round(2.40 * RATE)) / RATE
    ru_env = np.minimum(1.0, t_ru / 0.22) * np.exp(-t_ru / 1.15)
    mix_at(stone, apply_eq(np.resize(eng, (len(t_ru), 2)) * ru_env[:, None], [biquad_sos("lp", 340.0)]), 0.08, 0.30)
    # Heel stomp @ 1.00s
    mix_at(stone, sub_punch(0.55, 82.0, 32.0, 0.16), 1.00, 0.62)
    mix_at(stone, norm_peak(trim_onset(load_audio(k_imp / "impactMining_000.ogg"))), 1.00, 0.56)
    mix_at(stone, norm_peak(trim_onset(load_audio(k_imp / "impactPlank_medium_001.ogg"))), 1.005, 0.42)
    # Heavy swings before slam
    mix_at(stone, norm_peak(trim_onset(pitch_shift_speed(load_audio(oga_swish / "swish-7.wav"), 0.86))), 1.52, 0.44, pan=-0.45)
    mix_at(stone, norm_peak(trim_onset(pitch_shift_speed(load_audio(oga_swish / "swish-9.wav"), 0.82))), 2.22, 0.56, pan=0.35)
    # Main ground shatter slam @ 2.96s
    mix_at(stone, sub_punch(1.10, 88.0, 26.0, 0.34), 2.96, 1.00)
    mix_at(stone, norm_peak(trim_onset(load_audio(k_sci / "lowFrequency_explosion_001.ogg"))), 2.96, 0.85)
    mix_at(stone, norm_peak(trim_onset(load_audio(k_sci / "explosionCrunch_002.ogg"))), 2.96, 0.62)
    mix_at(stone, norm_peak(trim_onset(load_audio(k_imp / "impactGlass_heavy_001.ogg"))), 2.965, 0.46, pan=-0.25)
    mix_at(stone, norm_peak(trim_onset(load_audio(k_imp / "impactMining_003.ogg"))), 2.97, 0.55, pan=0.25)
    # Rock debris & crystal fragments (3.00s .. 4.35s)
    rng_s = np.random.default_rng(3210)
    for k in range(16):
        when = 3.00 + float(rng_s.random() ** 1.65) * 1.25
        src_p = k_imp / (f"impactMining_00{k % 5}.ogg" if k % 2 == 0 else f"impactGlass_medium_00{k % 5}.ogg")
        frag = norm_peak(trim_onset(pitch_shift_speed(load_audio(src_p), 0.90 + rng_s.random() * 0.45)))
        mix_at(stone, frag, when, 0.28 * math.exp(-1.4 * (when - 3.00)), pan=float(rng_s.uniform(-0.9, 0.9)))
    stone = apply_eq(stone, [biquad_sos("hp", 24.0), biquad_sos("peaking", 58.0, 3.0), biquad_sos("highshelf", 4800.0, 3.2)])
    stone = stereo_reverb(stone, rt60=0.52, wet=0.18, predelay_ms=14.0, seed=3210)[: round(4.80 * RATE)]
    emit("ultimate-stone.wav", stone, drive=1.25, ceil=0.88)

    print(f"Mastered {len(report)} crisp 48 kHz WAV assets into {OUTPUT_DIR}")
    for name, st in report:
        print(
            f"  {name:28s} ch={st['ch']}  dur={st['dur']:5.3f}s  "
            f"peak={st['peak']:.3f}  rms={st['rms']:.3f}"
        )


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--packs-dir", type=Path, required=True)
    parser.add_argument("--neural-dir", type=Path, required=True)
    args = parser.parse_args()
    build_all(args.packs_dir, args.neural_dir)


if __name__ == "__main__":
    main()
