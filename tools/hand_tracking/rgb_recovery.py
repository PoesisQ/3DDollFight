"""Recover one missing Astra body from a fresh, station-paired RGB pose.

The visual range is estimated from the landmark model's body scale. Only a coherent
torso patch in registered physical depth grants metric root movement to the game.
"""

from __future__ import annotations

import math

import numpy as np
from leg_depth import LegDepthTrack, registered_depth, world_at

SIZE = np.array([640.0, 480.0])
# Out-of-frame or low-visibility joints stay absent. Head/spine use separate anatomical centres.
LANDMARKS = {
    2: 11,
    3: 13,
    16: 15,
    4: 19,
    5: 12,
    6: 14,
    17: 16,
    7: 20,
    10: 23,
    13: 24,
    11: 25,
    14: 26,
    12: 27,
    15: 28,
}
TORSO = [11, 12, 23, 24]
ZERO_MATRIX = [0.0] * 9


def usable_native_torso(body):
    """Metric/quality checks shared with RgbBodyFusion.UsableNativeTorso."""
    if not body or body.get("status") not in (2, 3):
        return False
    points = {}
    reliable = 0
    for joint in body.get("joints") or ():
        if not isinstance(joint, dict):
            continue
        kind = joint.get("type")
        quality = joint.get("status", 0)
        if kind not in (1, 2, 5, 8, 9, 10, 13) or quality not in (1, 2):
            continue
        p = joint.get("position") or {}
        xyz = (p.get("x"), p.get("y"), p.get("z"))
        if any(not isinstance(v, (int, float)) or not math.isfinite(v) for v in xyz):
            continue
        if not 250 < xyz[2] < 8000:
            continue
        points[kind] = xyz
        reliable += quality == 2
    if 1 not in points or 9 not in points or reliable < 2:
        return False
    if not 140 <= math.dist(points[1], points[9]) <= 900:
        return False
    if 2 in points and 5 in points:
        return 105 <= math.dist(points[2], points[5]) <= 680
    side = points.get(2) or points.get(5)
    return side is not None and 45 <= math.dist(side, points[1]) <= 360


def _visual_range(uv, world, visible, calibration):
    """Fit camera translation (no fitted rotation or scale) to the observed rays."""
    indices = [k for k in (11, 12, 23, 24, 13, 14, 25, 26, 27, 28, 0) if visible[k]]
    if len(indices) < 7 or not all(visible[TORSO]):
        return None
    image = uv[indices].copy()
    image[:, 0] = 639.0 - image[:, 0]  # The DirectShow feed has been mirrored for the player.
    fx, fy, cx, cy = 545.0, 545.0, 319.5, 239.5
    if calibration is not None:
        fx, fy = calibration.rgb[0, 0], calibration.rgb[1, 1]
        cx, cy = calibration.rgb[0, 2], calibration.rgb[1, 2]
    norm = (image - [cx, cy]) / [fx, fy]
    relative = world[indices]
    # Subtract the average over body landmarks to eliminate unknown image-plane translation.
    target = relative[:, :2] - norm * relative[:, 2, None]
    centred = norm - norm.mean(axis=0)
    denom = np.sum(centred * centred)
    if denom < 0.008:
        return None
    z = float(np.sum(centred * (target - target.mean(axis=0))) / denom)
    if not 650.0 <= z <= 5000.0:
        return None
    translation = (norm * z - target).mean(axis=0)
    camera_z = z + relative[:, 2]
    if np.any(camera_z < 300):
        return None
    residual = ((relative[:, :2] + translation) / camera_z[:, None] - norm) * [fx, fy]
    if np.median(np.linalg.norm(residual, axis=1)) > 16.0:
        return None
    return z


def _patch_depth(grid, xy, expected, tolerance):
    if grid is None:
        return None
    x, y = np.floor(xy / 4).astype(int)
    patch = grid[max(0, y - 2) : y + 3, max(0, x - 2) : x + 3].astype(float)
    values = patch[np.abs(patch - expected) <= tolerance]
    if values.size < 4:
        return None
    median = np.median(values)
    coherent = np.abs(values - median) <= 80
    return (
        float(np.median(values[coherent])) if coherent.sum() >= max(4, 0.65 * values.size) else None
    )


def _foreground_supported(grid, shoulders, hips, span, range_mm):
    # Four interior samples can all hit the wall behind an IR-transparent shirt.
    # A flat background alone must not grant metric arena displacement.
    for y, x in ((0.3, -1), (0.3, 1), (0.7, -1), (0.7, 1)):
        point = (1 - y) * shoulders + y * hips + [x * span, 0]
        if np.any(point < 0) or np.any(point >= SIZE):
            continue
        u, v = np.floor(point / 4).astype(int)
        patch = grid[max(0, v - 3) : v + 4, max(0, u - 3) : u + 4]
        depths = patch[patch < 65535]
        if depths.size >= 4 and np.median(depths) > range_mm + 140:
            return True
    return False


def _body(orientation, calibration, depth, body_id):
    if orientation.held or orientation.confidence < 0.55:
        return None
    if len(orientation.landmarks_uv) != 33 or len(orientation.landmarks_world) != 33:
        return None
    uv = (
        np.array([p if p is not None else (np.nan, np.nan) for p in orientation.landmarks_uv])
        * SIZE
    )
    world = np.asarray(orientation.landmarks_world, dtype=float) * 1000
    if world.shape != (33, 3):
        return None
    visible = np.isfinite(uv).all(axis=1) & np.isfinite(world).all(axis=1)
    visible &= (uv >= 0).all(axis=1) & (uv < SIZE).all(axis=1)
    if not all(visible[TORSO]):
        return None
    world = world - world[[23, 24]].mean(axis=0)
    shoulders = uv[[11, 12]].mean(axis=0)
    hips = uv[[23, 24]].mean(axis=0)
    if np.linalg.norm(shoulders - hips) < 30 or np.linalg.norm(uv[11] - uv[12]) < 14:
        return None
    fitted = _visual_range(uv, world, visible, calibration)
    if fitted is None:
        return None
    torso_length = np.linalg.norm(world[[11, 12]].mean(axis=0))
    if not 200 < torso_length < 800:
        return None
    # Use interior chest AND pelvis patches. Silhouette edges commonly sample a wall.
    center = uv[TORSO].mean(axis=0)
    center_dz = world[TORSO, 2].mean()
    grid, owned = registered_depth(depth, body_id, 0.55 * uv[TORSO] + 0.45 * center, fitted)
    depths = []
    for i in TORSO:
        point = 0.55 * uv[i] + 0.45 * center
        dz = 0.55 * world[i, 2] + 0.45 * center_dz
        z = _patch_depth(grid, point, fitted + dz, min(520, fitted * 0.24))
        depths.append(None if z is None else z - dz)
    present = [d for d in depths if d is not None]
    measured = (
        len(present) >= 3
        and np.ptp(present) < 180
        and _foreground_supported(
            grid, shoulders, hips, np.linalg.norm(uv[11] - uv[12]), np.median(present)
        )
    )
    root = float(np.median(present)) if measured else fitted
    joints = np.zeros((19, 3))
    screens = np.full((19, 2), np.nan)
    status = np.zeros(19, np.uint8)

    def locate(j, pixel, dz):
        z = root + dz
        observed = (
            _patch_depth(grid, pixel, z, 165) if measured and j not in (11, 12, 14, 15) else None
        )
        if observed is not None:
            z = observed
        if z <= 240:
            return
        xyz = world_at(pixel, z, calibration)
        if xyz is None or not np.isfinite(xyz).all():
            return
        joints[j], screens[j], status[j] = xyz, pixel, 2 if observed is not None else 1

    for j, i in LANDMARKS.items():
        if visible[i]:
            locate(j, uv[i], world[i, 2])
    head = [i for i in (0, 7, 8) if visible[i]]
    if head:
        locate(0, uv[head].mean(axis=0), world[head, 2].mean())
    if not all(status[[2, 5, 10, 13]]):
        return None

    def mix(j, a, b, ratio):
        joints[j] = (1 - ratio) * joints[a] + ratio * joints[b]
        screens[j] = (1 - ratio) * screens[a] + ratio * screens[b]
        status[j] = min(status[a], status[b])

    mix(1, 2, 5, 0.5)
    mix(9, 10, 13, 0.5)
    mix(8, 9, 1, 0.45)
    if status[0]:
        mix(18, 1, 0, 0.37)
    else:
        mix(18, 9, 1, 1.16)

    return joints, screens, status, root, bool(measured), (grid, owned), torso_length


def _validate_reach(joints, status, torso_length):
    def within_reach(a, b, maximum):
        return 15 < np.linalg.norm(joints[b] - joints[a]) < maximum

    # The wrist and ankle have their own image observations. When the elbow or
    # knee is occluded, validate the endpoint against the whole limb instead.
    for start, middle, end, upper, lower, torso_ratio in (
        (2, 3, 16, 525, 510, 1.8),
        (5, 6, 17, 525, 510, 1.8),
        (10, 11, 12, 690, 670, 2.4),
        (13, 14, 15, 690, 670, 2.4),
    ):
        if status[middle] and not within_reach(start, middle, upper):
            status[middle] = 0
        if status[end]:
            valid = (
                within_reach(middle, end, lower)
                if status[middle]
                else within_reach(start, end, min(upper + lower, torso_ratio * torso_length))
            )
            if not valid:
                status[end] = 0
    for wrist, hand in ((16, 4), (17, 7)):
        if not status[wrist] or (status[hand] and not within_reach(wrist, hand, 225)):
            status[hand] = 0


class BodyRecovery:
    def __init__(self):
        self.reset(None)

    def reset(self, session):
        self.session = session
        self.legs = [LegDepthTrack(), LegDepthTrack()]
        self.centre = self.range = self.anchor = self.sample = None
        self.hits = 0
        self.stamp = self.native_stamp = self.first = -1e6
        self.track_id = 240
        self.native_id = self.native_sequence = None
        self.native_run = 0
        self.leg_depth_stamp = None
        self.owner_id = 0

    def update(self, feed, pose, fresh, depth, calibration, stamp):
        if (
            feed is None
            or not feed.is_fresh()
            or not feed.session
            or abs(1000 * feed.updated_at - stamp) > 140
        ):
            self.sample = None
            return None
        if feed.session != self.session:
            self.reset(feed.session)
        if feed.body_id:
            if self.owner_id and self.owner_id != feed.body_id:
                self.hits = 0
                self.sample = self.centre = self.anchor = self.range = None
                for leg in self.legs:
                    leg.clear()
            self.owner_id = feed.body_id
        native = min(
            (body for body in feed.tracked_bodies() if usable_native_torso(body)),
            key=lambda body: body["id"] != feed.body_id,
            default=None,
        )
        if native is None:
            self.native_run = 0
        elif native["id"] != self.native_id or feed.frame["sequence"] > self.native_sequence:
            self.native_run = self.native_run + 1 if native["id"] == self.native_id else 1
            self.native_id, self.native_sequence = native["id"], feed.frame["sequence"]
        # Keep processing visible RGB during isolated native detections. Clearing
        # the RGB track here costs three exposures to reacquire after each blink.
        rgb_active = self.sample is not None and stamp - self.stamp <= 280
        if native is not None and (not rgb_active or self.native_run >= 3):
            for leg in self.legs:
                leg.clear()
            self.sample = None
            self.hits = 0
            self.native_stamp = stamp
            hip = feed.joint(9)
            if hip is not None and native["id"] == feed.body_id:
                self.range = float(hip[2])
                self.anchor = np.asarray(hip)
                self.track_id = feed.body_id
            return None
        if stamp - self.stamp > 280 and stamp - self.native_stamp > 400:
            self.hits = 0
            self.range = self.centre = self.anchor = self.sample = None
        if not fresh or pose is None or stamp - self.native_stamp < 100:
            return None
        # A second torso must never establish an identity or restart it after a gap.
        same_person = pose.person_count == 1 or (
            pose.continues_recovered_body and self.reference_torso(stamp) is not None
        )
        observation = _body(pose, calibration, depth, feed.body_id) if same_person else None
        if observation is None:
            self.hits = 0
            self.sample = None
            for leg in self.legs:
                leg.clear()
            return None
        joints, screens, status, root, measured, surface, torso_length = observation
        centre = screens[9]
        if self.centre is not None and np.linalg.norm(centre - self.centre) > 68:
            self.hits = 0
            self.anchor = self.range = self.sample = None
            for leg in self.legs:
                leg.clear()
        # A late depth field may still describe the torso, while a fast shoe
        # has moved to a different surface in the colour exposure.
        grid, owned = surface
        depth_stamp = getattr(depth, "stamp_ms", stamp)
        if abs(stamp - depth_stamp) > 45 or depth_stamp == self.leg_depth_stamp:
            grid = None
        if grid is not None:
            self.leg_depth_stamp = depth_stamp
        for track, start in zip(self.legs, (10, 13), strict=True):
            region = slice(start, start + 3)
            track.fit(
                joints[region], screens[region], status[region], grid, calibration, stamp, owned
            )
        _validate_reach(joints, status, torso_length)
        # Model scale cannot measure travel along the optical axis. Keep the old range
        # for this track only; gradually reacquire a discrepant physical range.
        target = root if measured or self.range is None else self.range
        if measured and self.range is not None and abs(target - self.range) > 100:
            target = self.range + np.clip(target - self.range, -85.0, 85.0)
            measured = False
            status[status > 0] = 1
        if target != root:
            z = joints[9, 2] + target - root
            # Anchor all three coordinates on the measured hip pixel's ray: changing
            # only Z moves an off-centre person sideways during a range handoff.
            hip = world_at(centre, z, calibration)
            if hip is None:
                self.sample = None
                self.hits = 0
                return None
            shift = hip - joints[9]
            joints[status > 0] += shift
            if np.linalg.norm(shift) > 1:
                # An inferred root can retain the measured relative shape, but
                # translated endpoints no longer represent absolute depth readings.
                status[status == 2] = 1
        if not self.hits:
            self.first = stamp
            if self.anchor is None or np.linalg.norm(joints[9] - self.anchor) > 600:
                self.track_id = 240 + ((self.track_id - 239) % 15)
        self.hits += 1
        self.stamp = stamp
        self.centre = centre
        self.range = float(target)
        self.anchor = joints[9]
        if self.hits < 3 or stamp - self.first < 95:
            return None
        raw = feed.frame
        frame = {
            k: raw[k]
            for k in (
                "version",
                "session",
                "sequence",
                "timestampMs",
                "sourceFrame",
                "units",
                "simulated",
            )
        }
        points = [
            {
                "type": i,
                "status": int(status[i]),
                "position": dict(zip("xyz", np.round(joints[i], 1).tolist(), strict=True)),
                "orientation": ZERO_MATRIX,
            }
            for i in range(19)
        ]
        frame["bodies"] = [
            {
                "id": self.track_id,
                "status": 2,
                "rgbRecovered": True,
                "rootDepthMeasured": measured,
                "joints": points,
            }
        ]
        self.sample = (frame, {i: tuple(screens[i]) for i in range(19) if status[i]})
        return frame

    def preview(self, stamp):
        return self.sample if self.sample is not None and 0 <= stamp - self.stamp <= 170 else None

    def reference_torso(self, stamp):
        sample = self.preview(stamp)
        if sample is None:
            return None
        screens = sample[1]
        return screens[1], screens[9]
