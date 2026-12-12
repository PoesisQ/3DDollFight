"""Sample the paired Astra's depth surface underneath a detected UVC palm."""

from __future__ import annotations

import socket
import struct
from collections import deque
from dataclasses import dataclass

import cv2
import numpy as np
from leg_depth import registered_depth, surface_joint

HEADER = struct.Struct("<4sHHQ48sI4f30f")
GRID = (120, 160)
COUNT = GRID[0] * GRID[1]
SIZE = HEADER.size + 3 * COUNT
MAX_SKEW_MS = 75
PALM = [0, 5, 9, 13, 17]


def _camera(params):
    fx, fy, cx, cy = params
    return np.array(((fx, 0, cx), (0, fy, cy), (0, 0, 1)), dtype=np.float64)


class Calibration:
    """Factory depth/colour optics and the SDK's separate body-world projection."""

    def __init__(self, mirrored, values):
        data = np.asarray(values, dtype=np.float64)
        self.mirrored = bool(mirrored)
        self.fx, self.fy, self.cx, self.cy = data[:4]
        self.ir, self.rgb = _camera(data[4:8]), _camera(data[8:12])
        self.rotation = data[12:21].reshape(3, 3)
        self.translation = data[21:24]
        self.ir_dist, self.rgb_dist = data[24:29], data[29:34]
        focals = np.abs(data[[0, 1, 4, 5, 8, 9]])
        if (
            not np.isfinite(data).all()
            or not np.all((focals > 100) & (focals < 2000))
            or not np.allclose(self.rotation.T @ self.rotation, np.eye(3), atol=0.015)
            or abs(np.linalg.det(self.rotation) - 1) > 0.02
            or np.linalg.norm(self.translation) > 200
        ):
            raise ValueError("Invalid Astra calibration")
        y, x = np.indices(GRID)
        pixels = np.column_stack((4 * x.ravel() + 2, 4 * y.ravel() + 2)).astype(np.float64)
        self.ir_rays = self._ir_rays(pixels)

    def _ir_rays(self, pixels):
        if self.mirrored:
            pixels = pixels.copy()
            pixels[:, 0] = 639 - pixels[:, 0]
        xy = cv2.undistortPoints(pixels[:, None, :], self.ir, self.ir_dist).reshape(-1, 2)
        return np.column_stack((xy, np.ones(len(xy))))

    def _colour_pixels(self, points):
        # Factory R/T takes unmirrored IR optical coordinates to RGB, in mm.
        rgb = points @ self.rotation.T + self.translation
        projected = cv2.projectPoints(
            rgb, (0.0, 0.0, 0.0), (0.0, 0.0, 0.0), self.rgb, self.rgb_dist
        )[0]
        uv = projected.reshape(-1, 2)
        uv[:, 0] = 639 - uv[:, 0]  # UvcFeed mirrors the DirectShow image once.
        return uv

    def project_world(self, world):
        x, y, z = world
        uv = np.array([[self.cx + self.fx * x / z, self.cy + self.fy * y / z]])
        return self._colour_pixels(self._ir_rays(uv) * z)[0]

    def world_at(self, pixel, depth_mm):
        uv = np.array([[[639.0 - pixel[0], pixel[1]]]], dtype=np.float64)
        ray = cv2.undistortPoints(uv, self.rgb, self.rgb_dist).ravel()
        direction = np.array([*ray, 1.0]) @ self.rotation
        origin = -self.translation @ self.rotation
        if direction[2] < 0.01:
            return None
        ir_point = origin + (depth_mm - origin[2]) / direction[2] * direction
        raw = cv2.projectPoints(
            ir_point.reshape(1, 3), (0.0, 0.0, 0.0), (0.0, 0.0, 0.0), self.ir, self.ir_dist
        )[0].ravel()
        if self.mirrored:
            raw[0] = 639 - raw[0]
        return np.array(
            [
                (raw[0] - self.cx) / self.fx * depth_mm,
                (raw[1] - self.cy) / self.fy * depth_mm,
                depth_mm,
            ]
        )


class DepthFrame:
    def __init__(self, packet, calibration):
        self.calibration = calibration
        self.stamp_ms = HEADER.unpack_from(packet)[3]
        self.mm = np.frombuffer(packet, "<u2", COUNT, HEADER.size)
        self.person = np.frombuffer(packet, np.uint8, COUNT, HEADER.size + 2 * COUNT)
        self._projected = None

    def range_coverage(self) -> tuple[float, float]:
        """Fraction of nonzero ranges in the whole depth grid and its central quarter."""
        grid = self.mm.reshape(GRID)
        h, w = grid.shape
        center = grid[h // 4 : 3 * h // 4, w // 4 : 3 * w // 4]
        return np.count_nonzero(grid) / grid.size, np.count_nonzero(center) / center.size

    def _project_surface(self):
        if self._projected is None:
            valid = (self.mm > 200) & (self.mm < 8000)
            z = self.mm[valid]
            if not len(z):
                return None
            points = self.calibration.ir_rays[valid] * z[:, None]
            self._projected = self.calibration._colour_pixels(points), z, self.person[valid]
        return self._projected

    def owns_pixel(self, body_id, pixel):
        surface = self._project_surface()
        if surface is None:
            return False
        uv, _, owners = surface
        near = np.all(np.abs(uv - pixel) <= 9.0, axis=1)
        local = owners[near]
        return np.count_nonzero(local == body_id) >= max(3, 0.5 * len(local)) and not np.any(
            (local != 0) & (local != body_id)
        )

    def palm_depth(self, body_id, palm):
        if not body_id or not np.any(self.person == body_id):
            return None
        surface = self._project_surface()
        if surface is None:
            return None
        uv, z, owners = surface
        # Contract the hull so fingers, sleeves and silhouette edges cannot
        # supply a depth for the palm. Require a coherent surface on entry.
        hull = cv2.convexHull(palm.astype(np.float32)).reshape(-1, 2)
        hull = 0.72 * hull + 0.28 * palm.mean(axis=0)
        if cv2.contourArea(hull.astype(np.float32)) < 45:
            return None
        near = np.all((uv >= hull.min(axis=0)) & (uv <= hull.max(axis=0)), axis=1)
        points, depths = uv[near], z[near]
        if len(depths) < 4:
            return None
        # OpenCV's default convexHull orientation has positive signed area.
        edges = np.roll(hull, -1, axis=0) - hull
        delta = points[:, None, :] - hull
        inside = np.all(edges[:, 0] * delta[:, :, 1] - edges[:, 1] * delta[:, :, 0] >= 0, axis=1)
        depths, ids = depths[inside], owners[near][inside]
        owned = ids == body_id
        if np.any((ids != 0) & ~owned) or owned.sum() < max(4, 0.7 * len(ids)):
            return None
        obscuring = depths[~owned]
        depths = depths[owned]
        median = float(np.median(depths))
        if np.count_nonzero(obscuring < median - 65) >= 2:
            return None
        close = depths[np.abs(depths.astype(float) - median) <= 40]
        if len(close) < max(4, 0.75 * len(depths)):
            return None
        return float(np.median(close))


def _native_leg_ranges(frame, body, orientation, swapped, pixel, offset):
    measured = {}
    grid = None
    for side in (0, 1):
        for kind, landmark in ((11 + 3 * side, 25), (12 + 3 * side, 27)):
            index = landmark + (side ^ int(swapped))
            target, parent_uv = pixel(index), pixel(index - 2)
            tracked = body.joint(kind, min_status=2)
            if target is None or parent_uv is None:
                continue
            parent = measured.get(kind - 1)
            if parent is None:
                parent = body.joint(kind - 1, min_status=2)
            if parent is None or not np.isfinite(parent).all() or not 250 < parent[2] < 8000:
                continue
            parent = np.asarray(parent)
            if np.linalg.norm(frame.calibration.project_world(parent) - (parent_uv - offset)) > 18:
                continue
            opposite = kind + (3 if side == 0 else -3)
            a, b = (body.joint(j, min_status=2) for j in (opposite - 1, opposite))
            if a is not None and b is not None:
                length = np.linalg.norm(np.subtract(a, b))
            elif len(getattr(orientation, "landmarks_world", ())) == 33:
                world = orientation.landmarks_world
                length = 1000 * np.linalg.norm(np.subtract(world[index], world[index - 2]))
            else:
                continue
            if not 180 <= length <= 650:
                continue
            if grid is None:
                grid, owned = registered_depth(frame, body.body_id)
                if owned is None:
                    return measured
            point = surface_joint(
                grid,
                parent_uv - offset,
                target - offset,
                parent,
                length,
                frame.calibration,
                owned,
                require_owner=True,
            )
            if point is None:
                continue
            if tracked is not None:
                if b is None or not np.isfinite([tracked, b]).all():
                    continue
                error = np.linalg.norm(point - tracked)
                agrees = error <= min(85, 0.18 * length)
                if not agrees and (
                    error < max(130, 0.30 * length) or np.linalg.norm(point - b) < 0.25 * length
                ):
                    # A small surface-to-joint offset or the opposite leg is ambiguous.
                    continue
                # Send agreement on the floor too: a real replant ends a previous discrepancy.
            measured[kind] = point
    return measured


def pose_rays(frame, body, orientation, swapped, colour_ms):
    """Colour rays and registered limb surfaces for one identified, time-matched SDK skeleton."""
    if (
        frame is None
        or body is None
        or not body.session
        or orientation is None
        or orientation.held
        or len(orientation.landmarks_uv) != 33
        or abs(frame.stamp_ms - colour_ms) > 50
        or abs(1000 * body.updated_at - colour_ms) > 65
        or not any(person is body.body for person in body.tracked_bodies())
    ):
        return None
    calibration = frame.calibration
    size = np.array([640, 480])

    def pixel(index):
        uv = orientation.landmarks_uv[index]
        return None if uv is None else size * uv

    # Confirm that both modalities agree on the player and compensate a small
    # UVC crop offset before using the limb residual. Side labels may be swapped.
    offsets = []
    for kind, landmark in ((2, 11 + int(swapped)), (5, 12 - int(swapped))):
        world = body.joint(kind, min_status=2)
        uv = pixel(landmark)
        if world is None or uv is None or not np.isfinite(world).all() or world[2] <= 200:
            return None
        offsets.append(uv - calibration.project_world(world))
    if max(map(np.linalg.norm, offsets)) > 40 or np.linalg.norm(offsets[0] - offsets[1]) > 22:
        return None
    offset = (offsets[0] + offsets[1]) * 0.5
    skew = int(
        np.ceil(max(abs(frame.stamp_ms - colour_ms), abs(frame.stamp_ms - 1000 * body.updated_at)))
    )
    measured = {}
    if body.body_id and skew <= 45 and getattr(orientation, "person_count", 1) == 1:
        measured = _native_leg_ranges(frame, body, orientation, swapped, pixel, offset)
    rays = []
    # Astra names the terminal leg joint 'Foot'; MediaPipe 27/28 are ankles.
    for left_kind, right_kind, left_landmark in ((3, 6, 13), (11, 14, 25), (12, 15, 27)):
        for side, kind in enumerate((left_kind, right_kind)):
            uv = pixel(left_landmark + (side ^ int(swapped)))
            if uv is None or (kind not in measured and body.joint(kind, min_status=2) is not None):
                continue
            world = body.joint(kind)
            target = uv - offset
            if kind not in measured:
                if world is None or not np.isfinite(world).all() or not 200 < world[2] < 8000:
                    continue
                residual = np.linalg.norm(calibration.project_world(world) - target)
                if residual <= max(16.0, 90.0 * abs(calibration.rgb[0, 0]) / world[2]):
                    continue
                if not frame.owns_pixel(body.body_id, target):
                    continue
            # Encode the colour ray at two SDK world Z planes. The consumer can
            # then use its own predicted depth without treating RGB as metric depth.
            near, far = (calibration.world_at(target, z) for z in (1500.0, 2500.0))
            if near is None or far is None or not np.isfinite([near, far]).all():
                continue
            dx, dy = (far[:2] - near[:2]) / 1000
            rays.append(
                dict(
                    type=kind,
                    x=round(near[0], 2),
                    y=round(near[1], 2),
                    dx=round(dx, 6),
                    dy=round(dy, 6),
                )
            )
            if kind in measured:
                rays[-1]["depthMm"] = round(measured[kind][2], 1)
    source = body.frame
    if not rays or source.get("sequence", -1) < 0 or source.get("timestampMs", -1) < 0:
        return None
    result = dict(
        bodySession=body.session,
        bodyId=body.body_id,
        bodySequence=source["sequence"],
        bodyTimestampMs=source["timestampMs"],
        joints=rays,
    )
    if measured:
        result.update(rangeStampMs=frame.stamp_ms, rangeSkewMs=skew)
    return result


@dataclass
class WristReference:
    stamp: int
    offset: np.ndarray
    confirmations: int
    world: np.ndarray


class WristDepthFeed:
    def __init__(self, port):
        self.socket = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
        try:
            self.socket.setsockopt(socket.SOL_SOCKET, socket.SO_RCVBUF, 1024 * 1024)
            self.socket.bind(("127.0.0.1", port))
            self.socket.setblocking(False)
        except OSError:
            self.socket.close()
            raise
        self.packets = deque(maxlen=8)
        self.calibration_key = self.calibration = None
        self.person_key = None
        self.offsets = {}
        self.last_depth_ms = self.blank_since_ms = None

    def close(self):
        self.socket.close()

    def blank_depth(self, colour_ms):
        """True only after a full second of recent, matched all-zero depth frames."""
        return (
            self.blank_since_ms is not None
            and abs(colour_ms - self.last_depth_ms) <= MAX_SKEW_MS
            and self.last_depth_ms - self.blank_since_ms >= 1000
        )

    def nearest(self, colour_ms, session, body_id):
        key = (session, body_id)
        if key != self.person_key:
            if self.person_key is None or session != self.person_key[0]:
                self.last_depth_ms = self.blank_since_ms = None
                self.packets.clear()
            self.offsets.clear()
            self.person_key = key
        while True:
            try:
                packet = self.socket.recv(65535)
            except (BlockingIOError, InterruptedError):
                break
            if len(packet) != SIZE or packet[:4] != b"DFW1":
                continue
            magic, w, h, stamp, source, mirrored, *params = HEADER.unpack_from(packet)
            if (w, h) != (640, 480) or mirrored > 1:
                continue
            if session and source.rstrip(b"\0") == session.encode("ascii", errors="replace"):
                self.packets.append((stamp, session, mirrored, params, packet))
        # The SDK can send a valid metric depth surface without fitting a person.
        # Its mask-dependent wrist path still requires a tracked body ID.
        if not session:
            return None
        matched = [
            p for p in self.packets if p[1] == session and abs(p[0] - colour_ms) <= MAX_SKEW_MS
        ]
        if not matched:
            return None
        stamp, _, mirrored, params, packet = min(matched, key=lambda p: abs(p[0] - colour_ms))
        calibration_key = (session, mirrored, tuple(params))
        if calibration_key != self.calibration_key:
            self.calibration_key = calibration_key
            self.offsets.clear()
            try:
                self.calibration = Calibration(mirrored, params)
            except ValueError:
                self.calibration = None
        if self.calibration is None:
            return None
        frame = DepthFrame(packet, self.calibration)
        if self.last_depth_ms is None or stamp > self.last_depth_ms:
            if frame.mm.any():
                self.blank_since_ms = None
            elif (
                self.blank_since_ms is None
                or self.last_depth_ms is None
                or stamp - self.last_depth_ms > 300
            ):
                self.blank_since_ms = stamp
            self.last_depth_ms = stamp
        return frame

    def measure(self, frame, hand, side, body, wrist_status, stamp):
        if (
            frame is None
            or body is None
            or not body.body_id
            or (body.session, body.body_id) != self.person_key
        ):
            return None
        screen = hand.get("screen")
        if screen is None:
            return None
        screen = np.asarray(screen, dtype=float)
        if screen.ndim != 2 or len(screen) <= max(PALM) or screen.shape[1] < 2:
            return None
        palm = screen[PALM, :2] * (640, 480)
        if not np.isfinite(palm).all() or np.any(palm < 0) or np.any(palm >= (640, 480)):
            return None
        wrist, elbow, shoulder = (16, 3, 2) if side == "Left" else (17, 6, 5)
        tracked = body.joint(wrist)
        # Factory intrinsics describe the sensor mode. The UVC crop and the
        # SDK's wrist centre can differ slightly. Validate the local residual
        # against an actual tracked wrist before allowing any replacement.
        if wrist_status == 2:
            if tracked is None or not 200 < tracked[2] < 8000:
                self.offsets.pop(side, None)
                return None
            offset = palm[0] - frame.calibration.project_world(tracked)
            if np.linalg.norm(offset) <= 52:
                z = frame.palm_depth(body.body_id, palm - offset)
                if z is not None and abs(z - tracked[2]) <= 85:
                    last = self.offsets.get(side)
                    count = 1
                    if (
                        last
                        and 0 < stamp - last.stamp <= 350
                        and np.linalg.norm(offset - last.offset) <= 20
                    ):
                        offset = 0.65 * last.offset + 0.35 * offset
                        count = last.confirmations + 1
                    self.offsets[side] = WristReference(stamp, offset, count, np.asarray(tracked))
                    return None
            self.offsets.pop(side, None)
            return None
        last = self.offsets.get(side)
        if last is None or last.confirmations < 2 or not 0 <= stamp - last.stamp <= 500:
            return None
        palm = palm - last.offset
        depth = frame.palm_depth(body.body_id, palm)
        if depth is None:
            return None
        world = frame.calibration.world_at(palm[0], depth)
        anchor = body.joint(shoulder)
        if world is None or anchor is None or np.linalg.norm(world - anchor) > 950:
            return None
        if np.linalg.norm(world - last.world) > 55 + 4 * min(stamp - last.stamp, 100):
            return None
        # An inferred elbow may still be beside the hip during a forward reach.
        middle = body.joint(elbow, min_status=2)
        if middle is not None and np.linalg.norm(world - middle) > 530:
            return None
        last.stamp = stamp
        last.world = world
        return tuple(float(v) for v in world)
