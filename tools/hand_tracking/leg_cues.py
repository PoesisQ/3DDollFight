"""Colour observations of anatomical arms, leg identity and shoe contact for one Astra body."""

import sys
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

import numpy as np

TOOLS = Path(__file__).resolve().parents[1]
MODEL = TOOLS / "gemini_tracking/models/pose_landmarker_full.task"
CHAIN = [11, 12, 13, 14, 15, 16, 23, 24, 25, 26, 27, 28]


def body_cues(uv, world, quality, shoulders, body_id, captured_ms):
    """One RGB solve for arms, lower-body identity and the existing swing cue."""
    if (
        body_id <= 0
        or not np.isfinite(uv[[11, 12, 23, 24]]).all()
        or not np.isfinite(shoulders).all()
    ):
        return None
    across, camera_across = shoulders[1] - shoulders[0], uv[12] - uv[11]
    span = np.linalg.norm(across) * np.linalg.norm(camera_across)
    torso = np.linalg.norm(uv[[23, 24]].mean(0) - uv[[11, 12]].mean(0))
    if (
        min(quality[[11, 12]]) < 0.65
        or torso < 0.095
        or span < 0.0012
        or np.dot(across, camera_across) < 0.42 * span
        or np.linalg.norm(uv[[11, 12]].mean(0) - shoulders.mean(0)) > 0.60 * torso
    ):
        return None
    p = world[CHAIN] * [1, -1, 1]  # camera right, up, depth away
    pixels = uv[CHAIN]
    visible = np.isfinite(p).all(1) & np.isfinite(pixels).all(1) & (abs(p) < 2).all(1)
    visible &= ((pixels > 0.006) & (pixels < 0.994)).all(1)
    scores = np.where(visible, np.nan_to_num(quality[CHAIN]), 0)
    pose = dict(
        bodyId=int(body_id),
        capturedMs=int(captured_ms),
        points=np.where(visible[:, None], p, 0).round(4).flatten().tolist(),
        score=scores.clip(0, 1).round(3).tolist(),
        ankleUV=np.where(visible[10:, None], pixels[10:], 0).round(5).flatten().tolist(),
    )
    return dict(
        bodyId=int(body_id),
        capturedMs=int(captured_ms),
        pose=pose,
        pixels=np.nan_to_num(pixels),
        leg=leg_cue(uv, world, quality, shoulders, body_id, captured_ms),
    )


def leg_cue(uv, world, quality, shoulders, body_id, captured_ms):
    # Label the leg in the *body* sender's convention. The camera and the
    # body SDK may call opposite sides of the same front-facing person left.
    indices = [11, 12, 23, 24, 25, 26, 27, 28]
    if (
        body_id <= 0
        or not np.isfinite(shoulders).all()
        or not np.isfinite(uv[indices]).all()
        or not np.isfinite(quality[indices]).all()
        or min(quality[11], quality[12]) < 0.65
    ):
        return None
    torso = np.linalg.norm(uv[[23, 24]].mean(0) - uv[[11, 12]].mean(0))
    match = np.linalg.norm(uv[[11, 12]].mean(0) - shoulders.mean(0))
    across = shoulders[1] - shoulders[0]
    colour_across = uv[12] - uv[11]
    agreement = np.dot(across, colour_across)
    if (
        torso < 0.095
        or match > torso * 0.68
        or abs(agreement) < 0.42 * np.linalg.norm(across) * np.linalg.norm(colour_across)
        or min(np.linalg.norm(across), np.linalg.norm(colour_across)) < 0.035
    ):
        return None
    down = uv[[27, 28], 1] - uv[[23, 24], 1]
    side = int(np.argmin(down))
    lift = (down[1 - side] - down[side]) / max(0.11, down[1 - side])
    hip, knee, ankle = 23 + side, 25 + side, 27 + side
    score = float(min(quality[[hip, knee, ankle, 28 - side]]))
    if (
        lift < 0.18
        or score < 0.58
        or world[28 - side, 1] - world[ankle, 1] < 0.105
        or np.any(uv[[hip, knee, ankle, 28 - side]] < 0.008)
        or np.any(uv[[hip, knee, ankle, 28 - side]] > 0.992)
    ):
        return None
    segments = np.diff(world[[hip, knee, ankle]], axis=0) * [1, -1, 1]
    lengths = np.linalg.norm(segments, axis=1)
    if not np.isfinite(lengths).all() or min(lengths) < 0.21 or max(lengths) > 0.66:
        return None
    directions = (segments / lengths[:, None]).round(5)
    # When the knee and shoe project onto the same few pixels, the lift can
    # be visible while the knee angle along the optical axis is ambiguous.
    silhouette = np.linalg.norm(np.diff(uv[[hip, knee, ankle]], axis=0), axis=1)
    bend_view = np.clip((min(silhouette) / torso - 0.18) / 0.44, 0, 1)
    return dict(
        bodyId=int(body_id),
        side=(1 - side if agreement < 0 else side),
        capturedMs=int(captured_ms),
        lift=round(float(min(1.8, lift)), 4),
        score=round(score, 4),
        bendView=round(float(bend_view), 4),
        thigh=directions[0].tolist(),
        shin=directions[1].tolist(),
    )


class ColourLegs:
    """One outstanding job per station, so pose inference cannot queue video frames."""

    def __init__(self):
        self.pool = ThreadPoolExecutor(max_workers=1, thread_name_prefix="dollfight-legs")
        self.detector = self.future = self.latest = None
        self.last_submit = -1.0
        self.disabled = False

    def sample(self, image, now, body_id, shoulders):
        if self.future is not None and self.future.done():
            try:
                self.latest = self.future.result()
            except Exception as error:
                print(f"彩色腿部观测已停用，身体骨架继续工作：{error}")
                self.disabled = True
                self.latest = None
            self.future = None
        if shoulders is None or body_id <= 0 or self.disabled:
            self.latest = None
            return None
        if self.future is None and now - self.last_submit >= 1 / 18:
            self.last_submit = now
            self.future = self.pool.submit(
                self._infer, image.copy(), int(now * 1000), body_id, shoulders
            )
        if (
            self.latest
            and self.latest["bodyId"] == body_id
            and 0 <= now * 1000 - self.latest["capturedMs"] < 160
        ):
            return self.latest
        return None

    def _infer(self, image, stamp, body_id, shoulders):
        if self.detector is None:
            if str(TOOLS) not in sys.path:
                sys.path.append(str(TOOLS))
            from gemini_tracking.body_pose import PoseDetector

            self.detector = PoseDetector(MODEL, 1, 0.53)
        result = self.detector.detect(image, stamp)
        if not result.pose_landmarks:
            return None
        points = result.pose_landmarks[0]
        uv = np.array([(p.x, p.y) for p in points])
        world = np.array([(p.x, p.y, p.z) for p in result.pose_world_landmarks[0]])
        quality = np.array([min(p.visibility, p.presence) for p in points])
        return body_cues(uv, world, quality, shoulders, body_id, stamp)

    def close(self):
        self.pool.shutdown(wait=True, cancel_futures=True)
        if self.detector is not None:
            self.detector.close()
