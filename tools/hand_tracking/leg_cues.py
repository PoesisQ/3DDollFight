"""Colour observations of anatomical arms, leg identity and shoe contact for one Astra body."""

import sys
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

import numpy as np

TOOLS = Path(__file__).resolve().parents[1]
MODEL = TOOLS / "gemini_tracking/models/pose_landmarker_full.task"
CHAIN = [11, 12, 13, 14, 15, 16, 23, 24, 25, 26, 27, 28]


def torso_matches(uv, quality, shoulders, hips=None, chest=None):
    """Bind a colour pose to the registered SDK body at the same exposure."""
    rgb_shoulders, rgb_hips = uv[[11, 12]], uv[[23, 24]]
    if not np.isfinite([rgb_shoulders, rgb_hips]).all():
        return False
    height = np.linalg.norm(rgb_shoulders.mean(0) - rgb_hips.mean(0))
    if not np.isfinite(quality[[11, 12, 23, 24]]).all() or height < 0.095:
        return False

    def ordered(sdk, rgb):
        axis, colour_axis = sdk[1] - sdk[0], rgb[1] - rgb[0]
        span = np.linalg.norm(axis) * np.linalg.norm(colour_axis)
        return span >= 0.0012 and axis @ colour_axis > 0.42 * span

    upper = np.isfinite(shoulders).all(1) if shoulders is not None else np.zeros(2, dtype=bool)
    if upper.all() and min(quality[[11, 12]]) >= 0.65:
        return ordered(shoulders, rgb_shoulders) and (
            np.linalg.norm(shoulders.mean(0) - rgb_shoulders.mean(0)) <= 0.60 * height
        )
    if hips is None or not np.isfinite(hips).all() or min(quality[[23, 24]]) < 0.72:
        return False
    if not ordered(hips, rgb_hips) or np.linalg.norm(hips - rgb_hips, axis=1).max() > 0.46 * height:
        return False
    # Require independent evidence above the waist so a passing body cannot
    # donate its raised leg to a nearby player's pelvis.
    upper &= quality[[11, 12]] >= 0.65
    if upper.any():
        return (
            np.linalg.norm(shoulders[upper] - rgb_shoulders[upper], axis=1).max() <= 0.52 * height
        )
    return (
        chest is not None
        and np.isfinite(chest).all()
        and (
            min(quality[[11, 12]]) >= 0.65
            and np.linalg.norm(chest - rgb_shoulders.mean(0)) <= 0.42 * height
        )
    )


def body_cues(uv, world, quality, shoulders, body_id, captured_ms, hips=None, chest=None):
    """One RGB solve for arms, lower-body identity and the existing swing cue."""
    if body_id <= 0 or not torso_matches(uv, quality, shoulders, hips, chest):
        return None
    p = world[CHAIN] * [1, -1, 1]  # camera right, up, depth away
    pixels = uv[CHAIN]
    visible = np.isfinite(p).all(1) & np.isfinite(pixels).all(1) & (abs(p) < 2).all(1)
    visible &= ((pixels > 0.006) & (pixels < 0.994)).all(1)
    scores = np.where(visible, np.nan_to_num(quality[CHAIN]), 0)
    # The heel-to-toe direction measures pitch directly when both points can
    # be separated in the image. Older receivers can ignore these two fields.
    shoe = world[[31, 32]] - world[[29, 30]]
    length = np.linalg.norm(shoe, axis=1)
    toe_pixels, heel_pixels = uv[[31, 32]], uv[[29, 30]]
    shoe_quality = np.minimum(quality[[31, 32]], quality[[29, 30]])
    shoe_seen = (
        np.isfinite(shoe).all(1) & np.isfinite(shoe_quality) & (length > 0.09) & (length < 0.42)
    )
    shoe_seen &= ((toe_pixels > 0.006) & (toe_pixels < 0.994)).all(1)
    shoe_seen &= ((heel_pixels > 0.006) & (heel_pixels < 0.994)).all(1)
    torso_height = np.linalg.norm(uv[[11, 12]].mean(0) - uv[[23, 24]].mean(0))
    shoe_seen &= np.linalg.norm(toe_pixels - heel_pixels, axis=1) > torso_height * 0.08
    pitch = np.degrees(np.arctan2(shoe[:, 1], np.linalg.norm(shoe[:, [0, 2]], axis=1)))
    pose = dict(
        bodyId=int(body_id),
        capturedMs=int(captured_ms),
        pelvisUV=uv[[23, 24]].mean(0).round(5).tolist(),
        torsoHeight=round(float(torso_height), 5),
        shoePitch=np.where(shoe_seen, pitch, 0).round(2).tolist(),
        shoeScore=np.where(shoe_seen, shoe_quality, 0).clip(0, 1).round(3).tolist(),
        points=np.where(visible[:, None], p, 0).round(4).flatten().tolist(),
        score=scores.clip(0, 1).round(3).tolist(),
        ankleUV=np.where(visible[10:, None], pixels[10:], 0).round(5).flatten().tolist(),
    )
    return dict(
        bodyId=int(body_id),
        capturedMs=int(captured_ms),
        pose=pose,
        pixels=np.nan_to_num(pixels),
        leg=_swing(uv, world, quality, body_id, captured_ms, False),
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
    return _swing(uv, world, quality, body_id, captured_ms, agreement < 0)


def _swing(uv, world, quality, body_id, captured_ms, reversed_sides):
    if not np.isfinite(uv[[23, 24, 25, 26, 27, 28]]).all():
        return None
    torso = np.linalg.norm(uv[[23, 24]].mean(0) - uv[[11, 12]].mean(0))
    down = uv[[27, 28], 1] - uv[[23, 24], 1]
    side = int(np.argmin(down))
    lift = (down[1 - side] - down[side]) / max(0.11, down[1 - side])
    hip, knee, ankle = 23 + side, 25 + side, 27 + side
    score = float(min(quality[[hip, knee, ankle, 28 - side]]))
    if (
        lift < 0.18
        or not np.isfinite(score)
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
        side=(1 - side if reversed_sides else side),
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

    def sample(self, image, now, body_id, shoulders, hips=None, chest=None):
        if self.future is not None and self.future.done():
            try:
                self.latest = self.future.result()
            except Exception as error:
                print(f"彩色腿部观测已停用，身体骨架继续工作：{error}")
                self.disabled = True
                self.latest = None
            self.future = None
        upper_count = np.isfinite(shoulders).all(1).sum() if shoulders is not None else 0
        has_hips = hips is not None and np.isfinite(hips).all()
        can_register = upper_count == 2 or (has_hips and (upper_count == 1 or chest is not None))
        if body_id <= 0 or self.disabled or not can_register:
            self.latest = None
            return None
        if self.future is None and now - self.last_submit >= 1 / 18:
            self.last_submit = now
            self.future = self.pool.submit(
                self._infer, image.copy(), int(now * 1000), body_id, shoulders, hips, chest
            )
        if (
            self.latest
            and self.latest["bodyId"] == body_id
            and 0 <= now * 1000 - self.latest["capturedMs"] < 160
        ):
            return self.latest
        return None

    def _infer(self, image, stamp, body_id, shoulders, hips, chest):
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
        return body_cues(uv, world, quality, shoulders, body_id, stamp, hips, chest)

    def close(self):
        self.pool.shutdown(wait=True, cancel_futures=True)
        if self.detector is not None:
            self.detector.close()
