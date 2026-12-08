"""Bake the 30 fps Quake and Stone reference recordings to Unity motion and audio assets.

Run in the project's pose-tracking Python environment with ffmpeg on PATH:
    python tools/bake_reference_ultimates.py quake.mp4 swing.mp4
"""
import argparse
from pathlib import Path
import struct
import subprocess
import wave

import cv2
import mediapipe as mp
import numpy as np


ROOT = Path(__file__).resolve().parents[1]
ASSETS = ROOT / "unity/Assets/Resources/DollFight"
# Original frame range and center of the visible attacker's shoulders at either end
# of each usable shot. Occluded intervals remain fully authored by the game.
SHOTS = {
    "quake": [(43, 94, .52, .37, .60, .54), (113, 137, .74, .48, .65, .45),
              (151, 166, .47, .48, .42, .46), (168, 182, .47, .46, .47, .49),
              (184, 199, .31, .49, .37, .52), (211, 231, .42, .51, .47, .53),
              (282, 300, .52, .54, .56, .48), (340, 387, .59, .48, .78, .52)],
    "swing": [(29, 65, .50, .47, .45, .49), (76, 90, .56, .62, .37, .49),
              (145, 169, .43, .45, .49, .39), (217, 236, .77, .58, .67, .67),
              (271, 316, .115, .50, .11, .55)],
}


def unit(vector):
    return vector / max(np.linalg.norm(vector), 1e-6)


def smooth(values):
    offsets = np.arange(-4, 5)
    kernel = np.exp(-.5 * (offsets / .9) ** 2)
    return np.convolve(np.pad(values, 4, mode="symmetric"), kernel / kernel.sum(), mode="valid")


def arm_directions(detection, hint):
    candidates = []
    for points, world in zip(detection.pose_landmarks, detection.pose_world_landmarks):
        image = np.array([(p.x, p.y, p.visibility) for p in points], dtype=np.float32)
        shoulder = (image[11, :2] + image[12, :2]) * .5
        error = np.linalg.norm((shoulder - hint) * [1, .74])
        if error <= .30:
            candidates.append((error, image, world))
    if not candidates:
        return None
    _, image, landmarks = min(candidates, key=lambda candidate: candidate[0])
    world = np.array([(p.x, -p.y, p.z) for p in landmarks], dtype=np.float32)
    up = unit(world[11] + world[12] - world[23] - world[24])
    right = world[12] - world[11]
    right = unit(right - up * np.dot(right, up))
    basis = np.stack([right, up, unit(np.cross(right, up))])
    result = np.zeros((2, 7), dtype=np.float32)
    for arm, (shoulder, elbow, wrist) in enumerate(((11, 13, 15), (12, 14, 16))):
        projected = image[[shoulder, elbow, wrist]]
        confidence = projected[:, 2].min()
        if np.any(projected[:, :2] < -.09) or np.any(projected[:, :2] > 1.09):
            confidence *= .3
        result[arm, :3] = basis @ unit(world[elbow] - world[shoulder])
        result[arm, 3:6] = basis @ unit(world[wrist] - world[elbow])
        result[arm, 6] = np.clip((confidence - .32) / .56, 0, 1)
    return result


def bake_motion(detector, video, name, start, end, dest):
    shots = SHOTS[name]
    counts = [[] for _ in shots]
    track = np.zeros(((end-start)//2 + 1, 2, 7), dtype=np.float32)
    capture = cv2.VideoCapture(str(video))
    try:
        if abs(capture.get(cv2.CAP_PROP_FPS)-30) > .01:
            raise ValueError(f"{video}: the reference timing requires 30 fps")
        for frame_index in range(end + 1):
            ok, frame = capture.read()
            if not ok:
                raise ValueError(f"{video}: missing frame {frame_index}")
            if frame_index < start or (frame_index - start) % 2:
                continue
            for shot_index, (first, last, x0, y0, x1, y1) in enumerate(shots):
                if first <= frame_index <= last:
                    h, w = frame.shape[:2]
                    thumb = cv2.resize(frame, (830, round(h*830/w)), interpolation=cv2.INTER_AREA)
                    rgb = cv2.cvtColor(thumb, cv2.COLOR_BGR2RGB)
                    found = detector.detect(mp.Image(image_format=mp.ImageFormat.SRGB, data=rgb))
                    u = (frame_index-first)/(last-first)
                    directions = arm_directions(found, np.array([x0+(x1-x0)*u, y0+(y1-y0)*u]))
                    if directions is not None:
                        index = (frame_index-start)//2
                        track[index] = directions
                        counts[shot_index].append(index)
                    break
    finally:
        capture.release()
    for observed in counts:
        if not observed:
            continue
        indices = np.arange(observed[0], observed[-1] + 1)
        edge = np.minimum(1, np.minimum(indices-indices[0]+.2, indices[-1]-indices+.2)/2)
        for arm in range(2):
            confidence = track[indices, arm, 6].copy()
            filtered = smooth(confidence)
            for axis in range(6):
                track[indices, arm, axis] = smooth(track[indices, arm, axis]*confidence)/np.maximum(.001, filtered)
            track[indices, arm, 6] = filtered * edge * .82
    dest.parent.mkdir(exist_ok=True, parents=True)
    dest.write_bytes(struct.pack("<ii", len(track), 15) + track.astype("<f4").tobytes())


def bake_audio(ffmpeg, video, start, end, dest):
    raw = subprocess.check_output([ffmpeg, "-v", "error", "-i", str(video), "-map", "0:a:0",
                                   "-ac", "2", "-ar", "48000", "-f", "s16le", "-"])
    source = np.frombuffer(raw, dtype="<i2").reshape(-1, 2)
    audio = source[start*1600:end*1600].astype(np.float64) * 3.72
    if len(audio) != (end-start)*1600:
        raise ValueError(f"{video}: truncated audio")
    audio[:576] *= np.linspace(0, 1, 576)[:, None]
    audio[-576:] *= np.linspace(1, 0, 576)[:, None]
    if np.max(np.abs(audio)) >= 32767:
        raise ValueError(f"{video}: normalization would clip")
    dest.parent.mkdir(exist_ok=True, parents=True)
    with wave.open(str(dest), "wb") as stream:
        stream.setparams((2, 2, 48000, 0, "NONE", "not compressed"))
        stream.writeframes(np.rint(audio).astype("<i2").tobytes())


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("quake", type=Path)
    parser.add_argument("swing", type=Path)
    parser.add_argument("--model", type=Path, default=ROOT / "tools/gemini_tracking/models/pose_landmarker_heavy.task")
    parser.add_argument("--ffmpeg", default="ffmpeg")
    parser.add_argument("--output", type=Path, default=ASSETS)
    args = parser.parse_args()
    vision = mp.tasks.vision
    settings = vision.PoseLandmarkerOptions(base_options=mp.tasks.BaseOptions(model_asset_buffer=args.model.read_bytes()),
        running_mode=vision.RunningMode.IMAGE, num_poses=2, min_pose_detection_confidence=.19, min_pose_presence_confidence=.22)
    with vision.PoseLandmarker.create_from_options(settings) as detector:
        for name, video, start, end in (("quake", args.quake, 43, 389), ("swing", args.swing, 29, 318)):
            bake_audio(args.ffmpeg, video, start, end, args.output / "Audio" / f"performance-{name}.wav")
            bake_motion(detector, video, name, start, end, args.output / "UltimateMotion" / f"{name}-arms.bytes")
