"""Causal confidence gating, One Euro smoothing and fixed-length projection."""

import numpy as np

from dollfight.kinematics import EDGES, PARENTS, two_bone_ik, unit

PREDICTION_S = 0.18
RECOVERY_S = 0.08


def _bounded(vector, limit):
    return vector * min(1.0, limit / max(np.linalg.norm(vector), 1e-8))


class SkeletonSolver:
    def __init__(self, rest, *, cutoff=1.7, beta=4.0, smoothing=True, constraints=True):
        self.rest = np.asarray(rest, dtype=float)
        self.lengths = np.array(
            [0] + [np.linalg.norm(rest[i] - rest[p]) for i, p in enumerate(PARENTS) if p >= 0]
        )
        self.cutoff, self.beta = cutoff, beta
        self.smoothing, self.constraints = smoothing, constraints
        self.previous_time = None
        self.filtered = self.rest.copy()
        self.last_observed = self.rest.copy()
        self.last_seen = np.full(19, -np.inf)
        self.derivative = np.zeros_like(self.rest)
        self.velocity = np.zeros_like(self.rest)
        self.acceleration = np.zeros_like(self.rest)
        self.anchor = self.rest.copy()
        self.parent_anchor = self.rest.copy()
        self.parent_velocity = np.zeros_like(self.rest)
        self.parent_acceleration = np.zeros_like(self.rest)
        self.parent_seen = np.zeros(19, dtype=bool)
        self.recovery_end = np.full(19, -np.inf)
        self.recovery_offset = np.zeros_like(self.rest)
        self.previous_valid = np.zeros(19, dtype=bool)

    def _prediction(self, joint, age, valid):
        age = min(age, PREDICTION_S)
        v_time = -0.14 * np.expm1(-age / 0.14)
        a_time = -0.06 * np.expm1(-age / 0.06)
        prediction = (
            self.anchor[joint]
            + self.velocity[joint] * v_time
            + 0.5 * self.acceleration[joint] * a_time**2
        )
        parent = PARENTS[joint]
        if parent >= 0 and valid[parent] and self.parent_seen[joint]:
            # Transport the limb with its measured proximal joint, predicting
            # only the remaining relative motion across the gap.
            prediction += (
                self.filtered[parent]
                - self.parent_anchor[joint]
                - self.parent_velocity[joint] * v_time
                - 0.5 * self.parent_acceleration[joint] * a_time**2
            )
        return prediction

    def process(self, observed, confidence, time_s):
        if self.previous_time is not None and time_s <= self.previous_time:
            raise ValueError("Frame timestamps must increase")
        dt = 1 / 30 if self.previous_time is None else time_s - self.previous_time
        gap = dt > 0.3
        dt = min(dt, 0.1)
        valid = np.isfinite(observed).all(axis=1) & (confidence >= 0.35)
        if self.previous_time is not None and not gap:
            move = observed - self.last_observed
            displacement = np.linalg.norm(move, axis=1)
            age = time_s - self.last_seen
            valid &= (displacement < 0.15 + 8 * np.minimum(age, 0.3)) | (age > 0.3)
            expected = self.velocity * np.minimum(age, PREDICTION_S)[:, None]
            innovation = np.linalg.norm(move - expected, axis=1)
            consistent = np.sum(move * expected, axis=1) > (
                0.5 * displacement * np.linalg.norm(expected, axis=1)
            )
            valid &= (innovation <= max(0.25, 6.5 * dt)) | consistent | (age > PREDICTION_S)
        states = []
        for i in range(19):
            age = time_s - self.last_seen[i]
            if valid[i]:
                new_track = not np.isfinite(age) or gap
                returning = not self.previous_valid[i] and not new_track
                previous_output = self.filtered[i].copy()
                if new_track or age > PREDICTION_S:
                    self.derivative[i] = self.velocity[i] = self.acceleration[i] = 0
                else:
                    # Divide by the observation interval, including dropped frames.
                    velocity = (observed[i] - self.last_observed[i]) / age
                    derivative_alpha = 1 / (1 + 1 / (2 * np.pi * age))
                    self.derivative[i] += derivative_alpha * (velocity - self.derivative[i])
                    dv = -np.expm1(-age / 0.045) * (_bounded(velocity, 9) - self.velocity[i])
                    self.velocity[i] += dv
                    self.acceleration[i] += -np.expm1(-age / 0.07) * (
                        _bounded(dv / age, 40) - self.acceleration[i]
                    )
                if new_track or returning or not self.smoothing:
                    self.filtered[i] = observed[i]
                else:
                    cutoff = self.cutoff + self.beta * np.linalg.norm(self.derivative[i])
                    alpha = 1 / (1 + 1 / (2 * np.pi * cutoff * dt))
                    self.filtered[i] = self.anchor[i] + alpha * (observed[i] - self.anchor[i])
                self.anchor[i] = self.filtered[i]
                if returning and self.smoothing:
                    self.recovery_offset[i] = previous_output - self.anchor[i]
                    self.recovery_end[i] = time_s + RECOVERY_S - min(dt, RECOVERY_S)
                if not new_track and time_s < self.recovery_end[i]:
                    remaining = (self.recovery_end[i] - time_s) / RECOVERY_S
                    self.filtered[i] += self.recovery_offset[i] * remaining**2 * (3 - 2 * remaining)
                self.last_observed[i] = observed[i]
                self.last_seen[i] = time_s
                parent = PARENTS[i]
                self.parent_seen[i] = parent >= 0 and valid[parent]
                if self.parent_seen[i]:
                    self.parent_anchor[i] = self.filtered[parent]
                    self.parent_velocity[i] = self.velocity[parent]
                    self.parent_acceleration[i] = self.acceleration[parent]
                states.append("observed")
            else:
                if self.previous_valid[i]:
                    # Include any still-active reacquisition correction at the loss boundary.
                    self.anchor[i] = self.filtered[i]
                if age <= PREDICTION_S:
                    self.filtered[i] = self._prediction(i, age, valid)
                    states.append("predicted")
                else:
                    parent = PARENTS[i]
                    if parent >= 0:
                        neutral = self.filtered[parent] + self.rest[i] - self.rest[parent]
                        gain = (
                            -np.expm1(-min(dt, age - PREDICTION_S) / 0.14)
                            if np.isfinite(age)
                            else 1
                        )
                        if np.isfinite(age) and age - dt <= PREDICTION_S:
                            self.filtered[i] = self._prediction(i, PREDICTION_S, valid)
                        self.filtered[i] += gain * (neutral - self.filtered[i])
                    states.append("missing")
        solved = self.filtered.copy()
        if self.constraints:
            for parent, child in EDGES:
                direction = unit(
                    solved[child] - solved[parent], unit(self.rest[child] - self.rest[parent])
                )
                solved[child] = solved[parent] + direction * self.lengths[child]
            # Preserve bend direction while preventing hyperextension; analytic IK.
            for a, b, c in ((5, 6, 7), (8, 9, 10), (11, 12, 13), (15, 16, 17)):
                ab, bc = self.lengths[b], self.lengths[c]
                reach = np.linalg.norm(solved[c] - solved[a])
                maximum = np.sqrt(ab * ab + bc * bc - 2 * ab * bc * np.cos(np.deg2rad(177)))
                minimum = np.sqrt(ab * ab + bc * bc - 2 * ab * bc * np.cos(np.deg2rad(18)))
                if reach > maximum or reach < minimum:
                    target = solved[a] + unit(solved[c] - solved[a]) * np.clip(
                        reach, minimum, maximum
                    )
                    solved[b], solved[c] = two_bone_ik(solved[a], target, ab, bc, solved[b])
                    for parent, child in EDGES:
                        if parent == c:
                            solved[child] = (
                                solved[parent]
                                + unit(solved[child] - solved[parent]) * self.lengths[child]
                            )
        self.previous_time = time_s
        self.previous_valid = valid.copy()
        return solved, states, valid
