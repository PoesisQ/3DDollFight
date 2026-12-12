"""Builds ``dollfight-hands-4`` datagrams for the Unity receiver.

Version 4 adds where the wrist *is*, in the sensor's millimetres. Versions 1-3
carried only the hand's own frame, which says how the palm is turned but not
where in the room it sits; the avatar then had to take the wrist from the body
tracker, and that tracker loses both wrists for as long as the hands are held in
front of the chest - the arm froze mid-pose while the fingers kept moving. The
position comes from the palm's pixel at the depth of the arm's own joints, so it
is the picture's own answer and not another model's guess.

Version 3 added the hand's own axes; the 21 joints are expressed *inside* the
hand frame, so they say where the fingers are but not how the palm is rolled
around the forearm. Version 2 carried the skeleton only, version 1 only the 15
finger curls; the receiver still accepts all four.

Kept separate from the tracker so the wire format can be asserted in tests
without MediaPipe or a camera.
"""

from __future__ import annotations

import json
import math
import time
from collections.abc import Iterable, Mapping

import numpy as np
import skeleton

VERSION = 4
LEGACY_VERSIONS = (1, 2, 3)
CURL_COUNT = 15
JOINT_COUNT = skeleton.LANDMARK_COUNT
COORD_COUNT = JOINT_COUNT * 3
AXIS_COUNT = 9
SIDES = ("Left", "Right")


def _clean_curls(values: Iterable[float]) -> list[float]:
    curls = list(values)
    if len(curls) != CURL_COUNT:
        raise ValueError(f"curls must have {CURL_COUNT} values, got {len(curls)}")
    cleaned = []
    for value in curls:
        number = float(value)
        if not math.isfinite(number):
            number = 0.0
        cleaned.append(round(min(1.0, max(0.0, number)), 4))
    return cleaned


def _clean_joints(local) -> list[float]:
    points = np.asarray(local, dtype=np.float64)
    if points.shape != (JOINT_COUNT, 3):
        raise ValueError(f"joints must be {(JOINT_COUNT, 3)}, got {points.shape}")
    if not np.all(np.isfinite(points)):
        raise ValueError("joints contain non-finite values")
    clipped = np.clip(points, -skeleton.LOCAL_LIMIT, skeleton.LOCAL_LIMIT)
    return [round(float(value), 4) for value in clipped.reshape(-1)]


def _clean_basis(axes) -> list[float]:
    """Nine numbers: the hand frame's x, y and z unit vectors."""
    values = np.asarray(axes, dtype=np.float64).reshape(-1)
    if values.size != AXIS_COUNT:
        raise ValueError(f"basis must have {AXIS_COUNT} values, got {values.size}")
    if not np.all(np.isfinite(values)):
        raise ValueError("basis contains non-finite values")
    normalised = values.reshape(3, 3)
    lengths = np.linalg.norm(normalised, axis=1)
    if np.any(lengths < 1e-6):
        raise ValueError("basis contains a zero axis")
    normalised = normalised / lengths[:, None]
    return [round(float(value), 4) for value in normalised.reshape(-1)]


def _clean_wrist(values) -> list[float] | None:
    """The wrist's sensor position in millimetres, or ``None`` if unusable."""
    if values is None:
        return None
    numbers = [float(value) for value in values]
    if len(numbers) != 3 or any(not math.isfinite(value) for value in numbers):
        return None
    x, y, z = numbers
    # 0.2 m to 8 m from the lens is the room this rig works in; anything
    # outside it is a projection that went wrong, and a wrist half a metre
    # behind the head is worse for the avatar than no wrist at all.
    if z < 200.0 or z > 8000.0 or abs(x) > 4000.0 or abs(y) > 4000.0:
        return None
    return [round(x, 1), round(y, 1), round(z, 1)]


def hand_entry(
    side: str,
    confidence: float,
    local,
    scale_mm: float,
    curls,
    gesture: str = "unknown",
    basis=None,
    wrist=None,
) -> dict:
    if side not in SIDES:
        raise ValueError(f"side must be one of {SIDES}, got {side!r}")
    entry = {
        "side": side,
        "confidence": round(float(min(1.0, max(0.0, confidence))), 3),
        "gesture": gesture,
        "scaleMm": round(float(scale_mm), 2),
        "joints": _clean_joints(local),
        "curls": _clean_curls(curls),
        "basis": _clean_basis(basis),
    }
    cleaned = _clean_wrist(wrist)
    if cleaned is not None:
        entry["wrist"] = cleaned
    return entry


def _clean_angle(value: float) -> float:
    number = float(value)
    if not math.isfinite(number):
        raise ValueError("orientation yaw must be finite")
    wrapped = (number + 180.0) % 360.0 - 180.0
    return round(180.0 if wrapped == -180.0 else wrapped, 2)


def encode(
    session: str,
    sequence: int,
    timestamp_ms: int,
    hands: Iterable[Mapping],
    orientation=None,
    pose_rays=None,
    recovered_body=None,
    *,
    capture_host_ms=None,
    processing_ms=None,
) -> bytes:
    message: dict = {
        "version": VERSION,
        "session": session,
        "sequence": int(sequence),
        "timestampMs": int(timestamp_ms),
        "hands": list(hands),
    }
    if pose_rays is not None:
        message["poseRays"] = pose_rays
    if recovered_body is not None:
        message["recoveredBody"] = recovered_body
    if orientation is not None:
        conf = float(getattr(orientation, "confidence", 0.0))
        if not math.isfinite(conf):
            conf = 0.0
        message.update(
            hasBodyOrientation=True,
            backFacing=bool(getattr(orientation, "back_facing", False)),
            bodyConfidence=round(min(1.0, max(0.0, conf)), 3),
            chestYaw=_clean_angle(getattr(orientation, "chest_yaw", 0.0)),
            pelvisYaw=_clean_angle(getattr(orientation, "pelvis_yaw", 0.0)),
            headYaw=_clean_angle(getattr(orientation, "head_yaw", 0.0)),
        )
    if capture_host_ms is not None and processing_ms is not None:
        message["captureHostMs"] = capture_host_ms
        message["processingMs"] = round(processing_ms, 3)
        message["sendHostMs"] = round(time.perf_counter() * 1000, 3)
    return json.dumps(message, separators=(",", ":")).encode("utf-8")
