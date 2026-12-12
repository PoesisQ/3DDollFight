"""Visual 360-degree body orientation and front/back disambiguation.

Orbbec Astra's depth body tracker fits a front-facing silhouette: once a player
turns past 90 degrees so their back faces the lens, the depth tracker swaps left
and right limbs and keeps reporting a chest that faces the camera. MediaPipe's
RGB pose landmarker sees facial features, ears, hair, clothing and 3D shoulder
depth, so running its lightweight model every couple of colour frames resolves
front vs back and supplies continuous 360-degree pelvis, chest and head yaw.

Yaw convention (degrees in (-180, 180]):
* ``0``: player faces the camera (avatar faces the opponent).
* ``+90``: player turned 90 degrees clockwise from above (to their own right).
* ``180``: player's back faces the camera (avatar's back faces the opponent).
* ``-90``: player turned 90 degrees counter-clockwise (to their own left).
"""

from __future__ import annotations

import math
from dataclasses import dataclass
from pathlib import Path

import numpy as np
import skeleton
from tracker import image_frame

try:
    import cv2
    import mediapipe as mp
    from mediapipe.tasks import python as mp_tasks
    from mediapipe.tasks.python import vision as mp_vision
except ImportError:  # pragma: no cover
    cv2 = None
    mp = None
    mp_tasks = None
    mp_vision = None

REPO_ROOT = Path(__file__).resolve().parents[2]
POSE_MODEL_DIR = REPO_ROOT / "tools" / "gemini_tracking" / "models"
DEFAULT_POSE_MODELS = (
    POSE_MODEL_DIR / "pose_landmarker_lite.task",
    POSE_MODEL_DIR / "pose_landmarker_full.task",
)

NOSE = 0
LEFT_EAR = 7
RIGHT_EAR = 8
LEFT_SHOULDER = 11
RIGHT_SHOULDER = 12
LEFT_WRIST = 15
RIGHT_WRIST = 16
LEFT_HIP = 23
RIGHT_HIP = 24
LANDMARK_COUNT = 33

MIN_SHOULDER_SPAN_M = 0.06
MIN_HIP_SPAN_M = 0.05
MAX_WAIST_TWIST_DEG = 65.0
MAX_NECK_TWIST_DEG = 85.0

# Temporal continuity parameters on S^1.
SMOOTH_TAU = 0.055
MAX_TURN_RATE_DEG = 720.0
JUMP_DEG = 110.0
JUMP_CONFIRM_S = 0.12
HOLD_SECONDS = 1.20

# Hysteresis around +/-90 degrees so standing side-on never chatters front/back.
BACK_ENTER_DEG = 98.0
BACK_EXIT_DEG = 82.0


def wrap_degrees(angle: float) -> float:
    """Wrap an angle in degrees to (-180, 180]."""
    wrapped = (float(angle) + 180.0) % 360.0 - 180.0
    return 180.0 if wrapped == -180.0 else wrapped


def delta_degrees(source: float, target: float) -> float:
    """Shortest signed turn in degrees from ``source`` to ``target``."""
    return wrap_degrees(float(target) - float(source))


@dataclass(frozen=True)
class BodyOrientation:
    chest_yaw: float
    pelvis_yaw: float
    head_yaw: float
    back_facing: bool
    confidence: float
    left_wrist_uv: tuple[float, float] | None = None
    right_wrist_uv: tuple[float, float] | None = None
    held: bool = False
    # Unfiltered RGB landmarks in the caller's feed space for this exposure.
    # Held orientation frames keep their yaw but carry no joint observations.
    landmarks_uv: tuple[tuple[float, float] | None, ...] = ()
    # MediaPipe camera axes, metres relative to the hips, for this exposure only.
    landmarks_world: tuple = ()
    person_count: int = 1
    continues_recovered_body: bool = False


def solve_pose_orientation(
    world_landmarks,
    screen_landmarks,
    visibility=None,
    previous_back_facing: bool = False,
    mirrored_input: bool = False,
) -> BodyOrientation | None:
    """Compute 360-degree chest, pelvis and head yaw from one unmirrored RGB pose.

    When ``mirrored_input`` is True, ``world_landmarks`` and ``screen_landmarks``
    came from an unmirrored copy of a selfie-mirrored feed, so returned wrist UV
    coordinates are mapped back (`u -> 1 - u`) into the caller's feed space.
    """
    world = np.asarray(world_landmarks, dtype=np.float64)
    screen = np.asarray(screen_landmarks, dtype=np.float64)
    if world.shape != (LANDMARK_COUNT, 3) or screen.shape[0] != LANDMARK_COUNT:
        return None
    if not np.all(np.isfinite(world[[LEFT_SHOULDER, RIGHT_SHOULDER]])):
        return None
    vis = (
        np.ones(LANDMARK_COUNT, dtype=np.float64)
        if visibility is None
        else np.asarray(visibility, dtype=np.float64)
    )
    if vis[LEFT_SHOULDER] < 0.25 or vis[RIGHT_SHOULDER] < 0.25:
        return None

    # Enforce x-right, y-down, z-into-scene across all MediaPipe Tasks builds.
    aligned = image_frame(world, screen[:, :2])

    sh_right = aligned[RIGHT_SHOULDER] - aligned[LEFT_SHOULDER]
    sh_dx, sh_dz = float(sh_right[0]), float(sh_right[2])
    sh_span = math.hypot(sh_dx, sh_dz)
    if sh_span < MIN_SHOULDER_SPAN_M:
        return None
    chest_yaw = wrap_degrees(math.degrees(math.atan2(sh_dz, -sh_dx)))

    head_yaw = chest_yaw
    both_ears = (
        vis[LEFT_EAR] >= 0.15
        and vis[RIGHT_EAR] >= 0.15
        and np.all(np.isfinite(aligned[[LEFT_EAR, RIGHT_EAR]]))
    )
    nose_and_ear = (
        vis[NOSE] >= 0.25
        and max(vis[LEFT_EAR], vis[RIGHT_EAR]) >= 0.15
        and np.all(np.isfinite(aligned[[NOSE, LEFT_EAR, RIGHT_EAR]]))
    )
    if both_ears or nose_and_ear:
        ear_mid = 0.5 * (aligned[LEFT_EAR] + aligned[RIGHT_EAR])
        fx, fz = 0.0, 0.0
        if vis[NOSE] >= 0.20 and np.all(np.isfinite(aligned[NOSE])):
            nose_vec = aligned[NOSE] - ear_mid
            nx, nz = float(nose_vec[0]), float(nose_vec[2])
            n_len = math.hypot(nx, nz)
            if n_len > 0.02:
                fx += 0.65 * (nx / n_len)
                fz += 0.65 * (nz / n_len)
        if both_ears:
            ear_right = aligned[RIGHT_EAR] - aligned[LEFT_EAR]
            ex, ez = float(ear_right[0]), float(ear_right[2])
            e_len = math.hypot(ex, ez)
            if e_len > 0.02:
                fx += 0.35 * (-ez / e_len)
                fz += 0.35 * (ex / e_len)
        if math.hypot(fx, fz) > 0.15:
            raw_head_yaw = wrap_degrees(math.degrees(math.atan2(-fx, -fz)))
            # Near side profile (+/-90 deg), projected lateral shoulder span |sh_dx|
            # shrinks while monocular shoulder Z can invert sign (+90 <-> -90).
            # Flip sh_dz when the visible nose/ear vector clearly points the other way.
            head_diff = delta_degrees(chest_yaw, raw_head_yaw)
            if abs(sh_dx) < max(0.14, 0.48 * sh_span) and abs(head_diff) > 115.0:
                flipped_chest = wrap_degrees(-chest_yaw)
                if abs(delta_degrees(flipped_chest, raw_head_yaw)) < abs(head_diff):
                    chest_yaw = flipped_chest
                else:
                    chest_yaw = wrap_degrees(raw_head_yaw)
                head_diff = delta_degrees(chest_yaw, raw_head_yaw)
            clamped_neck = max(-MAX_NECK_TWIST_DEG, min(MAX_NECK_TWIST_DEG, head_diff))
            head_yaw = wrap_degrees(chest_yaw + clamped_neck)

    pelvis_yaw = chest_yaw
    if (
        vis[LEFT_HIP] >= 0.25
        and vis[RIGHT_HIP] >= 0.25
        and np.all(np.isfinite(aligned[[LEFT_HIP, RIGHT_HIP]]))
    ):
        hip_right = aligned[RIGHT_HIP] - aligned[LEFT_HIP]
        h_dx, h_dz = float(hip_right[0]), float(hip_right[2])
        h_span = math.hypot(h_dx, h_dz)
        if h_span >= MIN_HIP_SPAN_M:
            raw_pelvis_yaw = wrap_degrees(math.degrees(math.atan2(h_dz, -h_dx)))
            if (
                abs(h_dx) < max(0.11, 0.48 * h_span)
                and abs(delta_degrees(chest_yaw, raw_pelvis_yaw)) > 115.0
            ):
                flipped_pelvis = wrap_degrees(-raw_pelvis_yaw)
                if abs(delta_degrees(chest_yaw, flipped_pelvis)) < abs(
                    delta_degrees(chest_yaw, raw_pelvis_yaw)
                ):
                    raw_pelvis_yaw = flipped_pelvis
            waist_twist = max(
                -MAX_WAIST_TWIST_DEG,
                min(MAX_WAIST_TWIST_DEG, delta_degrees(chest_yaw, raw_pelvis_yaw)),
            )
            pelvis_yaw = wrap_degrees(chest_yaw + waist_twist)

    abs_yaw = abs(chest_yaw)
    if previous_back_facing:
        back_facing = abs_yaw >= BACK_EXIT_DEG
    else:
        back_facing = abs_yaw > BACK_ENTER_DEG

    conf = float(
        min(
            1.0,
            max(
                0.0,
                0.5 * (vis[LEFT_SHOULDER] + vis[RIGHT_SHOULDER]) * min(1.0, sh_span / 0.18),
            ),
        )
    )

    def _uv(idx: int, threshold: float = 0.35) -> tuple[float, float] | None:
        if (
            not np.isfinite(vis[idx])
            or vis[idx] < threshold
            or not np.isfinite(screen[idx, :2]).all()
        ):
            return None
        u, v = map(float, screen[idx, :2])
        if not (0 <= u < 1 and 0 <= v < 1):
            return None
        return (1.0 - u if mirrored_input else u, v)

    return BodyOrientation(
        chest_yaw=chest_yaw,
        pelvis_yaw=pelvis_yaw,
        head_yaw=head_yaw,
        back_facing=back_facing,
        confidence=conf,
        left_wrist_uv=_uv(LEFT_WRIST),
        right_wrist_uv=_uv(RIGHT_WRIST),
        held=False,
        landmarks_uv=tuple(_uv(idx, 0.7) for idx in range(LANDMARK_COUNT)),
    )


class _AngleFilter:
    """Continuous circular filter with turn-rate cap and jump confirmation."""

    def __init__(self) -> None:
        self.value: float | None = None
        self._pending: float | None = None
        self._pending_for: float = 0.0

    def reset(self) -> None:
        self.value = None
        self._pending = None
        self._pending_for = 0.0

    def step(self, target: float, dt: float) -> float:
        target = wrap_degrees(target)
        if self.value is None or dt <= 0.0 or dt > HOLD_SECONDS:
            self.value = target
            self._pending = None
            self._pending_for = 0.0
            return target

        diff = delta_degrees(self.value, target)
        if abs(diff) > JUMP_DEG:
            if self._pending is None or abs(delta_degrees(self._pending, target)) > 45.0:
                self._pending = target
                self._pending_for = 0.0
                return self.value
            self._pending_for += dt
            if self._pending_for < JUMP_CONFIRM_S:
                return self.value
            self.value = target
            self._pending = None
            self._pending_for = 0.0
            return target

        self._pending = None
        self._pending_for = 0.0
        max_step = MAX_TURN_RATE_DEG * min(dt, 0.15)
        clamped = max(-max_step, min(max_step, diff))
        gain = 1.0 - math.exp(-dt / SMOOTH_TAU)
        self.value = wrap_degrees(self.value + gain * clamped)
        return self.value


def resolve_pose_model(explicit: Path | None = None) -> Path | None:
    if explicit is not None:
        return explicit if explicit.is_file() else None
    for candidate in DEFAULT_POSE_MODELS:
        if candidate.is_file():
            return candidate
    return None


class BodyOrientationTracker:
    """Runs lightweight MediaPipe Pose on RGB frames to track 360-degree yaw."""

    def __init__(
        self,
        model_path: Path | None = None,
        pose_every: int = 2,
        min_confidence: float = 0.25,
        mirrored_feed: bool = True,
    ) -> None:
        self.pose_every = max(1, int(pose_every))
        self.mirrored_feed = bool(mirrored_feed)
        self._landmarker = None
        self._last_timestamp_ms = -1
        self._frame_count = 0
        self._chest_filter = _AngleFilter()
        self._pelvis_filter = _AngleFilter()
        self._head_filter = _AngleFilter()
        self._last: BodyOrientation | None = None
        self._last_at: float = -100.0
        self._last_solve_at: float | None = None
        self._back_facing: bool = False

        model = resolve_pose_model(model_path)
        if mp_vision is None or cv2 is None or model is None:
            return
        options = mp_vision.PoseLandmarkerOptions(
            base_options=mp_tasks.BaseOptions(model_asset_buffer=model.read_bytes()),
            running_mode=mp_vision.RunningMode.VIDEO,
            num_poses=2,
            min_pose_detection_confidence=float(min_confidence),
            min_pose_presence_confidence=float(min_confidence),
            min_tracking_confidence=float(min_confidence),
            output_segmentation_masks=False,
        )
        self._landmarker = mp_vision.PoseLandmarker.create_from_options(options)

    @property
    def available(self) -> bool:
        return self._landmarker is not None

    def reset(self) -> None:
        self._chest_filter.reset()
        self._pelvis_filter.reset()
        self._head_filter.reset()
        self._last = None
        self._last_at = -100.0
        self._last_solve_at = None
        self._back_facing = False

    def update(
        self,
        rgb: np.ndarray,
        now: float,
        timestamp_ms: int,
        body_torso_uv: tuple[float, float] | None = None,
        recovery_torso=None,
    ) -> tuple[BodyOrientation | None, bool]:
        """Return ``(orientation, freshly_updated)`` at timestamp ``now``."""
        if self._landmarker is None:
            return None, False

        self._frame_count += 1
        if (self._frame_count - 1) % self.pose_every != 0:
            return self._held(now), False

        if rgb.dtype != np.uint8:
            rgb = rgb.astype(np.uint8)
        h, w = rgb.shape[:2]
        max_dim = max(w, h)
        if max_dim > 480:
            scale = 480.0 / float(max_dim)
            small = cv2.resize(
                rgb,
                (max(64, int(round(w * scale))), max(64, int(round(h * scale)))),
                interpolation=cv2.INTER_AREA,
            )
        else:
            small = rgb
        # Astra SDK colour and UvcFeed are both selfie-mirrored (player's left
        # appears on the left of the frame). Unmirror before MediaPipe Pose so
        # clockwise turns (+90 right) keep their true physical sign.
        if self.mirrored_feed:
            small = np.ascontiguousarray(small[:, ::-1])
        elif not small.flags["C_CONTIGUOUS"]:
            small = np.ascontiguousarray(small)

        unmirrored_torso = (
            (1.0 - body_torso_uv[0], body_torso_uv[1])
            if (body_torso_uv is not None and self.mirrored_feed)
            else body_torso_uv
        )

        stamp = max(int(timestamp_ms), self._last_timestamp_ms + 1)
        self._last_timestamp_ms = stamp
        result = self._landmarker.detect_for_video(
            mp.Image(image_format=mp.ImageFormat.SRGB, data=small), stamp
        )
        matched = None
        candidates = result.pose_landmarks or ()
        if recovery_torso is not None and body_torso_uv is None and len(candidates) > 1:
            matched = self._isolated_torso(candidates, recovery_torso, self.mirrored_feed)
        chosen = self._pick_pose(result, unmirrored_torso, matched)
        if chosen is None:
            return self._held(now), False

        world, screen, vis = chosen
        raw = solve_pose_orientation(
            world,
            screen,
            vis,
            previous_back_facing=self._back_facing,
            mirrored_input=self.mirrored_feed,
        )
        if raw is None:
            return self._held(now), False

        dt = 1.0 / 15.0 if self._last_solve_at is None else max(1e-3, now - self._last_solve_at)
        self._last_solve_at = now
        chest = self._chest_filter.step(raw.chest_yaw, dt)
        pelvis = self._pelvis_filter.step(raw.pelvis_yaw, dt)
        head = self._head_filter.step(raw.head_yaw, dt)
        waist_delta = max(
            -MAX_WAIST_TWIST_DEG, min(MAX_WAIST_TWIST_DEG, delta_degrees(chest, pelvis))
        )
        pelvis = wrap_degrees(chest + waist_delta)
        neck_delta = max(-MAX_NECK_TWIST_DEG, min(MAX_NECK_TWIST_DEG, delta_degrees(chest, head)))
        head = wrap_degrees(chest + neck_delta)

        abs_yaw = abs(chest)
        if self._back_facing:
            self._back_facing = abs_yaw >= BACK_EXIT_DEG
        else:
            self._back_facing = abs_yaw > BACK_ENTER_DEG

        solved = BodyOrientation(
            chest_yaw=chest,
            pelvis_yaw=pelvis,
            head_yaw=head,
            back_facing=self._back_facing,
            confidence=raw.confidence,
            left_wrist_uv=raw.left_wrist_uv,
            right_wrist_uv=raw.right_wrist_uv,
            held=False,
            landmarks_uv=raw.landmarks_uv,
            landmarks_world=tuple(map(tuple, world)),
            person_count=len(result.pose_landmarks),
            continues_recovered_body=matched is not None,
        )
        self._last = solved
        self._last_at = now
        return solved, True

    def _held(self, now: float) -> BodyOrientation | None:
        if self._last is None:
            return None
        if now - self._last_at <= HOLD_SECONDS:
            return BodyOrientation(
                chest_yaw=self._last.chest_yaw,
                pelvis_yaw=self._last.pelvis_yaw,
                head_yaw=self._last.head_yaw,
                back_facing=self._last.back_facing,
                confidence=self._last.confidence,
                left_wrist_uv=self._last.left_wrist_uv,
                right_wrist_uv=self._last.right_wrist_uv,
                held=True,
            )
        self.reset()
        return None

    @staticmethod
    def _isolated_torso(poses, reference, mirrored):
        """Match an established track only if every other torso is spatially separate."""
        reference = np.asarray(reference, dtype=float)
        length = np.linalg.norm(reference[0] - reference[1])
        if not np.isfinite(length) or length < 30:
            return None
        centre = reference.mean(axis=0)
        selected = None
        for i, landmarks in enumerate(poses):
            if len(landmarks) != LANDMARK_COUNT:
                return None
            torso = [landmarks[j] for j in (LEFT_SHOULDER, RIGHT_SHOULDER, LEFT_HIP, RIGHT_HIP)]
            points = np.array([[p.x, p.y] for p in torso], dtype=float)
            if not np.isfinite(points).all():
                return None
            if mirrored:
                points[:, 0] = 1 - points[:, 0]
            # BodyRecovery stores screen joints on the 640 x 480 station grid.
            pair = points.reshape(2, 2, 2).mean(axis=1) * [640, 480]
            if np.linalg.norm(pair.mean(axis=0) - centre) > length:
                continue
            if selected is not None:
                return None
            if any(min(p.visibility or 0, getattr(p, "presence", None) or 0) < 0.7 for p in torso):
                return None
            if np.max(np.linalg.norm(pair - reference, axis=1)) > 0.45 * length:
                return None
            if not 0.70 < np.linalg.norm(pair[0] - pair[1]) / length < 1.43:
                return None
            selected = i
        return selected

    @staticmethod
    def _pick_pose(result, body_torso_uv: tuple[float, float] | None, selected_index=None):
        poses_screen = result.pose_landmarks or []
        poses_world = result.pose_world_landmarks or []
        count = min(len(poses_screen), len(poses_world))
        if count == 0:
            return None

        best = None
        best_score = -1e9
        if selected_index is not None and selected_index >= count:
            return None
        indices = range(count) if selected_index is None else (selected_index,)
        for idx in indices:
            lm = poses_screen[idx]
            wm = poses_world[idx]
            if len(lm) != LANDMARK_COUNT or len(wm) != LANDMARK_COUNT:
                continue
            screen = np.array([[p.x, p.y] for p in lm], dtype=np.float64)
            world = np.array([[p.x, p.y, p.z] for p in wm], dtype=np.float64)
            vis = np.array(
                [
                    min(
                        (v for v in (p.visibility, getattr(p, "presence", None)) if v is not None),
                        default=0.0,
                    )
                    for p in lm
                ],
                dtype=np.float64,
            )
            sh_mid = 0.5 * (screen[LEFT_SHOULDER] + screen[RIGHT_SHOULDER])
            if body_torso_uv is not None:
                dist = math.hypot(sh_mid[0] - body_torso_uv[0], sh_mid[1] - body_torso_uv[1])
                max_dist = 0.75 if count == 1 else 0.55
                if dist > max_dist:
                    continue
                score = -dist
            else:
                span = float(np.linalg.norm(screen[RIGHT_SHOULDER] - screen[LEFT_SHOULDER]))
                centre_bias = -abs(float(sh_mid[0]) - 0.5) * 0.25
                score = span + centre_bias
            if score > best_score:
                best_score = score
                best = (world, screen, vis)
        return best

    def close(self) -> None:
        if self._landmarker is not None:
            self._landmarker.close()
            self._landmarker = None

    def __enter__(self) -> BodyOrientationTracker:
        return self

    def __exit__(self, *_) -> None:
        self.close()


def is_astra_side_swapped(body, orientation: BodyOrientation | None) -> bool:
    """True when Astra's Left/Right joint labels are inverted relative to ``orientation``.

    In Astra's mirrored coordinate space (+x right on preview, +z away from lens),
    a player rotated by ``chest_yaw`` has anatomical ``RightShoulder - LeftShoulder``
    along ``(cos(yaw), sin(yaw))`` in ``(x, z)``. When the dot product with Astra's
    reported shoulder vector is negative, Astra has swapped Left and Right.
    """
    if orientation is None:
        return False
    if body is None:
        return orientation.back_facing
    left = body.joint(2)  # Astra LeftShoulder
    right = body.joint(5)  # Astra RightShoulder
    if left is None or right is None:
        return orientation.back_facing
    dx = float(right[0]) - float(left[0])
    dz = float(right[2]) - float(left[2])
    span = math.hypot(dx, dz)
    if span < 75.0:
        return orientation.back_facing
    rad = math.radians(orientation.chest_yaw)
    align = (dx * math.cos(rad) + dz * math.sin(rad)) / span
    if align < -0.10:
        return True
    if align > 0.10:
        return False
    return orientation.back_facing


def pair_hands_with_pose(detected: list[dict], orientation: BodyOrientation | None) -> bool:
    """Assign ``Left``/``Right`` to detected hands from RGB pose wrists at any yaw."""
    if not detected or orientation is None:
        return False
    lw, rw = orientation.left_wrist_uv, orientation.right_wrist_uv
    if lw is None or rw is None:
        return False
    if math.hypot(lw[0] - rw[0], lw[1] - rw[1]) < 0.05:
        return False

    def _wrist_uv(hand: dict) -> tuple[float, float] | None:
        scr = hand.get("screen")
        if scr is None or len(scr) <= skeleton.WRIST:
            return None
        return float(scr[skeleton.WRIST][0]), float(scr[skeleton.WRIST][1])

    if len(detected) == 2:
        p0, p1 = _wrist_uv(detected[0]), _wrist_uv(detected[1])
        if p0 is None or p1 is None:
            return False
        cost_lr = math.hypot(p0[0] - lw[0], p0[1] - lw[1]) + math.hypot(
            p1[0] - rw[0], p1[1] - rw[1]
        )
        cost_rl = math.hypot(p0[0] - rw[0], p0[1] - rw[1]) + math.hypot(
            p1[0] - lw[0], p1[1] - lw[1]
        )
        if abs(cost_lr - cost_rl) < 0.03:
            return False
        if cost_lr < cost_rl:
            detected[0]["side"], detected[1]["side"] = "Left", "Right"
        else:
            detected[0]["side"], detected[1]["side"] = "Right", "Left"
        return True

    if len(detected) == 1:
        p0 = _wrist_uv(detected[0])
        if p0 is None:
            return False
        dl = math.hypot(p0[0] - lw[0], p0[1] - lw[1])
        dr = math.hypot(p0[0] - rw[0], p0[1] - rw[1])
        if min(dl, dr) > 0.18 or abs(dl - dr) < 0.04:
            return False
        detected[0]["side"] = "Left" if dl < dr else "Right"
        return True

    return False
