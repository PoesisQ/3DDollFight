"""Resolve the two depths where a colour ray intersects a measured-length leg segment."""

from collections import deque

import numpy as np


def world_at(pixel, depth, calibration):
    if calibration is not None:
        return calibration.world_at(pixel, depth)
    return np.array([(pixel[0] - 319.5) / 545, (239.5 - pixel[1]) / 545, 1.0]) * depth


def registered_depth(frame, body_id, torso_pixels=(), root=None):
    """Z-buffer in colour pixels. Mark only visible samples belonging to this player."""
    surface = frame._project_surface() if frame is not None else None
    if surface is None:
        return None, None
    pixels, depth, owners = surface
    valid = np.isfinite(pixels).all(axis=1) & (pixels >= 0).all(axis=1)
    valid &= (pixels < [640, 480]).all(axis=1) & (depth > 200) & (depth < 8000)
    x, y = (pixels[valid] / 4).astype(np.int32).T
    z = depth[valid]
    grid = np.full((120, 160), 65535, np.uint16)
    np.minimum.at(grid, (y, x), z)
    if owners is None:
        return grid, None
    ids = owners[valid]
    front = z == grid[y, x]
    if not body_id and root is not None and np.any(ids):
        # A segmentation can precede an SDK skeleton. Associate it only if
        # independent interior torso patches agree with the visual range.
        votes = []
        in_range = np.abs(z.astype(float) - root) < min(520, 0.24 * root)
        for point in torso_pixels:
            near = front & (np.abs(x - point[0] / 4) <= 2) & (np.abs(y - point[1] / 4) <= 2)
            local = ids[near & in_range]
            labels = np.unique(local[local != 0])
            if len(labels) == 1 and np.sum(local == labels[0]) >= max(4, 0.7 * len(local)):
                votes.append(labels[0])
        if len(votes) >= 3 and len(set(votes)) == 1:
            body_id = votes[0]
    foreign = front & (ids != 0) & (ids != body_id)
    grid[y[foreign], x[foreign]] = 65535
    if not body_id:
        return grid, None
    owned = np.zeros_like(grid, dtype=bool)
    selected = front & (ids == body_id)
    owned[y[selected], x[selected]] = True
    owned[y[foreign], x[foreign]] = False
    return grid, owned


def _patch(grid, pixel):
    if grid is None or not np.isfinite(pixel).all():
        return None
    x, y = np.floor(pixel / 4).astype(int)
    if not (0 <= y < grid.shape[0] and 0 <= x < grid.shape[1]):
        return None
    return grid[max(0, y - 1) : y + 2, max(0, x - 1) : x + 2]


def _local_range(grid, pixel):
    patch = _patch(grid, pixel)
    if patch is None:
        return None
    values = patch[patch < 65535]
    if len(values) < 4:
        return None
    centre = np.median(values)
    group = values[np.abs(values.astype(float) - centre) <= 75]
    return float(np.median(group)) if len(group) >= max(4, 0.7 * len(values)) else None


def _owned(mask, uv):
    patch = _patch(mask, uv)
    return patch is not None and np.count_nonzero(patch) >= max(4, 0.6 * patch.size)


def surface_joint(
    grid, parent_uv, uv, parent, length, calibration, owned=None, require_owner=False
):
    """A coherent endpoint and an interior segment distinguish a shoe from the background."""
    z = _local_range(grid, uv)
    if z is None:
        return None
    point = world_at(uv, z, calibration)
    if (
        point is None
        or not np.isfinite(point).all()
        or abs(np.linalg.norm(point - parent) - length) > 0.22 * length
    ):
        return None
    along = uv - parent_uv
    span = np.linalg.norm(along)
    midpoint = 0.5 * (parent_uv + uv)
    labelled = _owned(owned, uv) and _owned(owned, midpoint)
    if require_owner and not labelled:
        return None
    if span < 12:
        # An end-on foot can cover its own shin. Only a labelled surface on
        # the near side of the parent is visible in this configuration.
        return point if labelled and parent[2] - z > 0.65 * length else None
    # The projected midpoint is the harmonic, not arithmetic, midpoint in depth.
    middle_z = 2 * parent[2] * z / (parent[2] + z)
    middle = _local_range(grid, midpoint)
    if middle is None or abs(middle - middle_z) > 90:
        return None
    if not labelled:
        normal = np.array([-along[1], along[0]]) / span * np.clip(0.35 * span, 14, 32)
        outside = [_local_range(grid, uv + normal), _local_range(grid, uv - normal)]
        if not any(v is not None and v > z + 120 for v in outside):
            return None
    return point


def _ray_points(parent, seed, slope, length):
    direction = slope / np.linalg.norm(slope)
    mid = seed + direction * np.dot(parent - seed, direction)
    square = length * length - np.dot(mid - parent, mid - parent)
    if square <= 0:
        return []
    half = np.sqrt(square) * direction
    return [p for p in (mid - half, mid + half) if 250 < p[2] < 8000]


class LegDepthTrack:
    """Causal, hip-relative paths. A depth reading constrains only its own joint."""

    def __init__(self):
        self.lengths = deque(maxlen=17)
        self.signed = None
        self.speed = np.zeros(2)
        self.last_depth = np.full(2, -np.inf)
        self.disagreement = np.full(2, np.nan)
        self.stamp = None

    def clear(self):
        self.lengths.clear()
        self.signed = None
        self.speed.fill(0)
        self.last_depth.fill(-np.inf)
        self.disagreement.fill(np.nan)
        self.stamp = None

    def fit(self, joints, pixels, status, grid, calibration, stamp, owned=None):
        hip, knee, ankle = joints
        if not np.all(status) or not np.isfinite(pixels).all():
            if status[0] and status[1] and not status[2] and grid is not None:
                length = np.linalg.norm(knee - hip)
                if self.lengths and self.stamp is not None and 0 < stamp - self.stamp <= 200:
                    length = np.median(self.lengths, axis=0)[0]
                if 165 <= length <= 690:
                    point = surface_joint(
                        grid, pixels[0], pixels[1], hip, length, calibration, owned
                    )
                    if point is not None:
                        joints[1], status[1] = point, 2
            self.clear()
            return
        dt = 0 if self.stamp is None else (stamp - self.stamp) / 1000
        if dt < 0 or dt > 0.20:
            self.clear()
        elif dt == 0 and self.stamp is not None:
            return
        self.stamp = stamp
        raw = np.array([np.linalg.norm(knee - hip), np.linalg.norm(ankle - knee)])
        plausible = (raw >= 165) & (raw <= 690)
        if not plausible.all() and (not self.lengths or grid is None):
            self.clear()
            return
        typical = np.median(self.lengths, axis=0) if self.lengths else raw
        # Keep a plausible RGB observation as one hypothesis. The personal lengths
        # also allow an independent surface to recover from foreshortened RGB bones.
        measured_k = surface_joint(grid, pixels[0], pixels[1], hip, typical[0], calibration, owned)
        if not plausible[0] and measured_k is None:
            self.clear()
            return
        k_seed = knee.copy() if measured_k is None else measured_k
        rays = []
        for pixel, seed in zip(pixels[1:], (k_seed, ankle), strict=True):
            far = world_at(pixel, seed[2] + 150, calibration)
            if far is None:
                self.clear()
                return
            ray = far - seed
            rays.append(ray / np.linalg.norm(ray))
        knees = [k_seed]
        if measured_k is None:
            knees.extend(
                p for p in _ray_points(hip, knee, rays[0], raw[0]) if abs(p[2] - knee[2]) > 30
            )
        candidates = []
        for k in knees:
            measured_a = surface_joint(
                grid, pixels[1], pixels[2], k, typical[1], calibration, owned
            )
            if measured_a is not None:
                feet = [measured_a]
            elif not plausible[1]:
                feet = []
            elif k is k_seed and measured_k is None:
                feet = [
                    ankle,
                    *(
                        p
                        for p in _ray_points(k, ankle, rays[1], raw[1])
                        if abs(p[2] - ankle[2]) > 30
                    ),
                ]
            else:
                feet = _ray_points(k, ankle, rays[1], typical[1])
            for a in feet:
                candidates.append((np.array([k - hip, a - hip]), measured_a is not None))
        if not candidates:
            # A well-observed knee remains usable even if the two spheres have
            # no physical intersection for this ankle pixel.
            if measured_k is not None:
                joints[1], status[1] = measured_k, 2
                if np.linalg.norm(ankle - measured_k) > 1.25 * typical[1]:
                    status[2] = 0
            self.clear()
            return
        if any(measured for _, measured in candidates):
            candidates = [(p, m) for p, m in candidates if m]
        # Front/back solutions differ in the signed component of each bone
        # along its endpoint's view ray. Hip translation or a rapidly moving
        # thigh must not look like a reversal of the shin.
        model = np.array([(knee - hip) @ rays[0], (ankle - knee) @ rays[1]])
        hypotheses = np.array([[p[0] @ rays[0], (p[1] - p[0]) @ rays[1]] for p, _ in candidates])
        observed = np.array([measured_k is not None, candidates[0][1]])
        self.last_depth[observed] = stamp
        anchored = stamp - self.last_depth < 350
        weight = np.where(anchored, 0.12, [0.78, 0.46])
        weight[observed] = 0
        difference = np.abs(hypotheses - model)
        cost = difference * weight
        if self.signed is not None:
            predicted = self.signed + np.clip(self.speed * dt, -130, 130)
            # Allow normal motion inside the exposure interval. With no range
            # return, only a large discontinuity can overturn the RGB model.
            slack = np.where(anchored, 18 + 550 * dt, 60 + 1550 * dt)
            inconsistent = stamp - self.disagreement > 320
            continuity = np.maximum(0, np.abs(hypotheses - predicted) - slack)
            cost += np.where(inconsistent & ~anchored, 0, continuity)
        best = np.argmin(cost.sum(axis=1))
        result = candidates[best][0]
        signed = hypotheses[best]
        if self.signed is not None:
            self.speed = 0.55 * (signed - self.signed) / dt + 0.45 * self.speed
        self.signed = signed
        differs = (difference[best] > 55) & ~observed
        self.disagreement[differs & np.isnan(self.disagreement)] = stamp
        self.disagreement[~differs] = np.nan
        joints[1:] = hip + result
        status[1] = 2 if measured_k is not None else 1
        status[2] = 2 if candidates[best][1] else 1
        lengths = [np.linalg.norm(result[0]), np.linalg.norm(result[1] - result[0])]
        if np.all(np.abs(np.asarray(lengths) - typical) < 0.22 * typical):
            self.lengths.append(lengths)
