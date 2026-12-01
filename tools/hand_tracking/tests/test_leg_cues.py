import sys
import unittest
from pathlib import Path

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from leg_cues import body_cues, leg_cue  # noqa: E402


class LegCueTests(unittest.TestCase):
    def setUp(self):
        self.uv = np.full((33, 2), 0.5)
        self.uv[[11, 12]] = [[0.60, 0.25], [0.40, 0.25]]
        self.uv[[23, 24]] = [[0.56, 0.51], [0.44, 0.51]]
        self.uv[[25, 26, 27, 28]] = [[0.56, 0.68], [0.42, 0.43], [0.56, 0.88], [0.41, 0.38]]
        self.world = np.zeros((33, 3))
        self.world[[25, 26, 27, 28]] = [
            [0, 0.4, 0],
            [0, -0.12, -0.37],
            [0, 0.8, 0],
            [0, -0.21, -0.76],
        ]
        self.q = np.ones(33)

    def cue(self, shoulders):
        return leg_cue(self.uv, self.world, self.q, shoulders, 37, 1000)

    def test_optical_pose_uses_anatomical_shoulders_and_masks_individual_offscreen_joints(self):
        shoulders = self.uv[[11, 12]]
        self.uv[15, 1] = -0.10
        result = body_cues(self.uv, self.world, self.q, shoulders, 37, 1000)
        self.assertEqual(result["pose"]["score"][4:6], [0, 1])
        self.assertEqual(result["pose"]["ankleUV"], self.uv[[27, 28]].flatten().tolist())
        self.assertIsNone(body_cues(self.uv, self.world, self.q, shoulders[::-1], 37, 1000))

    def test_raised_leg_uses_the_depth_skeletons_side_labels(self):
        shoulders = self.uv[[11, 12]]
        self.assertEqual(self.cue(shoulders)["side"], 1)
        mirrored = self.cue(shoulders[::-1])
        self.assertEqual((mirrored["side"], mirrored["bodyId"]), (0, 37))
        self.assertAlmostEqual(np.linalg.norm(mirrored["shin"]), 1, places=4)

    def test_other_person_clipped_ankle_and_low_confidence_are_ignored(self):
        self.assertIsNone(self.cue(self.uv[[11, 12]] + [0.35, 0]))
        self.q[28] = 0.32
        self.assertIsNone(self.cue(self.uv[[11, 12]]))
        self.q[28] = 1
        self.uv[28, 0] = 1.01
        self.assertIsNone(self.cue(self.uv[[11, 12]]))

    def test_knee_and_shoe_overlapping_in_the_image_weakens_only_the_bend(self):
        self.uv[26] = [0.70, 0.44]
        self.uv[28] = [0.92, 0.36]
        clear = self.cue(self.uv[[11, 12]])
        self.uv[26] = self.uv[28] + [0.004, 0.006]
        hidden = self.cue(self.uv[[11, 12]])
        self.assertEqual(clear["bendView"], 1)
        self.assertEqual(hidden["bendView"], 0)
        self.assertEqual(clear["lift"], hidden["lift"])
