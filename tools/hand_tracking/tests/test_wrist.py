"""Where the hand packet says the wrist is, and why it has to say it.

The body tracker drops both wrists for as long as the hands are held in front of
the chest - the depth image cannot separate a forearm from the torso - and the
avatar's arm then keeps its last rotation while the fingers carry on moving.
These tests pin the replacement: the palm's pixel at the depth of the arm's own
joints, in the sensor's millimetres.
"""

from __future__ import annotations

import sys
import unittest
from pathlib import Path

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

import run  # noqa: E402
import skeleton  # noqa: E402


def hand(u: float, v: float) -> dict:
    """A detected hand whose wrist landmark sits at pixel ``u, v`` of 640x480."""
    screen = np.zeros((skeleton.LANDMARK_COUNT, 2), dtype=float)
    screen[:] = (0.5, 0.5)
    screen[skeleton.WRIST] = (u / 640.0, v / 480.0)
    return {"side": "Left", "score": 0.9, "screen": screen}


class FakeBody:
    """Only ``joint`` is used, and only for joints the test gives."""

    def __init__(self, joints=None):
        self._joints = joints or {}

    def joint(self, kind):
        return self._joints.get(kind)


class WristPositionTests(unittest.TestCase):
    def test_centre_of_the_picture_is_on_the_axis(self):
        # u,v at the principal point: no sideways component, and the depth is
        # the one the arm's joints reported, unchanged.
        body = FakeBody({16: (10.0, 5.0, 1500.0)})
        wrist = run.wrist_millimetres(hand(320, 240), body, "Left")
        self.assertAlmostEqual(wrist[0], 0.0, places=3)
        self.assertAlmostEqual(wrist[1], 0.0, places=3)
        self.assertAlmostEqual(wrist[2], 1500.0, places=3)

    def test_a_palm_at_the_side_of_the_picture_is_to_the_side_of_the_body(self):
        body = FakeBody({16: (0.0, 0.0, 1500.0)})
        left = run.wrist_millimetres(hand(160, 240), body, "Left")
        right = run.wrist_millimetres(hand(480, 240), body, "Left")
        self.assertAlmostEqual(left[0], -1500.0 * 160.0 / run.FOCAL_X, places=3)
        self.assertAlmostEqual(right[0], 1500.0 * 160.0 / run.FOCAL_X, places=3)
        # Picture y grows down, the sensor's y grows up.
        high = run.wrist_millimetres(hand(320, 120), body, "Left")
        self.assertAlmostEqual(high[1], 1500.0 * 120.0 / run.FOCAL_Y, places=3)

    def test_depth_falls_back_to_the_arm_when_the_wrist_is_lost(self):
        # The case this exists for: joint 16 is gone (status 0 reaches here as
        # None), the elbow is still there, and the arm's depth is the best
        # answer available. Without the fallback the hand gets no position at
        # all, which is the freeze being fixed.
        body = FakeBody({3: (0.0, 0.0, 1720.0), 2: (0.0, 0.0, 1800.0)})
        wrist = run.wrist_millimetres(hand(320, 240), body, "Left")
        self.assertAlmostEqual(wrist[2], 1720.0, places=3)
        _, source = run.wrist_observation(hand(320, 240), body, "Left")
        self.assertEqual(source, 3)

    def test_span_uses_colour_pixel_aspect(self):
        screen = hand(320, 240)["screen"]
        screen[5], screen[17] = (0.482, 0.53), (0.532, 0.53)
        screen[9] = (0.5, 0.55)
        width, length = run.image_palm_span(screen)
        self.assertAlmostEqual(width, 32.0, places=3)
        self.assertAlmostEqual(length, 24.0, places=3)

    def test_no_depth_anywhere_means_no_position(self):
        self.assertIsNone(run.wrist_millimetres(hand(320, 240), FakeBody(), "Left"))
        self.assertIsNone(run.wrist_millimetres(hand(320, 240), None, "Left"))

    def test_a_palm_outside_the_picture_is_refused(self):
        body = FakeBody({16: (0.0, 0.0, 1500.0)})
        self.assertIsNone(run.wrist_millimetres(hand(-4, 240), body, "Left"))


if __name__ == "__main__":
    unittest.main()
