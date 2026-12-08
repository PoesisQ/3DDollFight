"""Tests for 360-degree visual body orientation and front/back disambiguation."""

from __future__ import annotations

import math
import sys
import unittest
from pathlib import Path

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

import body_orientation as bo  # noqa: E402
import skeleton  # noqa: E402


def synthetic_pose(
    chest_yaw_deg: float,
    pelvis_yaw_deg: float | None = None,
    head_yaw_deg: float | None = None,
    y_up: bool = False,
):
    """Build 33 MediaPipe world + screen landmarks at an arbitrary 360-degree yaw.

    Unmirrored camera axes: +x right in image, +y down (or +y up when ``y_up``),
    +z into scene away from lens. Facing the camera (0 deg) puts the person's
    anatomical right shoulder at x = -0.20, left shoulder at x = +0.20, and nose
    at z = -0.14 ahead of the ear midpoint.
    """
    if pelvis_yaw_deg is None:
        pelvis_yaw_deg = chest_yaw_deg
    if head_yaw_deg is None:
        head_yaw_deg = chest_yaw_deg

    world = np.zeros((bo.LANDMARK_COUNT, 3), dtype=np.float64)
    screen = np.full((bo.LANDMARK_COUNT, 2), 0.5, dtype=np.float64)
    vis = np.ones(bo.LANDMARK_COUNT, dtype=np.float64)

    c_rad = math.radians(chest_yaw_deg)
    p_rad = math.radians(pelvis_yaw_deg)
    h_rad = math.radians(head_yaw_deg)

    # Anatomical right vector at yaw theta: (-cos(theta), 0, +sin(theta)).
    sh_half = np.array([-0.20 * math.cos(c_rad), 0.0, 0.20 * math.sin(c_rad)])
    world[bo.RIGHT_SHOULDER] = np.array([0.0, -0.22, 0.0]) + sh_half
    world[bo.LEFT_SHOULDER] = np.array([0.0, -0.22, 0.0]) - sh_half

    hip_half = np.array([-0.14 * math.cos(p_rad), 0.0, 0.14 * math.sin(p_rad)])
    world[bo.RIGHT_HIP] = np.array([0.0, 0.28, 0.0]) + hip_half
    world[bo.LEFT_HIP] = np.array([0.0, 0.28, 0.0]) - hip_half

    ear_half = np.array([-0.07 * math.cos(h_rad), 0.0, 0.07 * math.sin(h_rad)])
    head_forward = np.array([-math.sin(h_rad), 0.0, -math.cos(h_rad)])
    ear_centre = np.array([0.0, -0.44, 0.0])
    world[bo.RIGHT_EAR] = ear_centre + ear_half
    world[bo.LEFT_EAR] = ear_centre - ear_half
    world[bo.NOSE] = ear_centre + 0.13 * head_forward

    wrist_half = np.array([-0.34 * math.cos(c_rad), 0.0, 0.34 * math.sin(c_rad)])
    world[bo.RIGHT_WRIST] = np.array([0.0, 0.05, 0.0]) + wrist_half
    world[bo.LEFT_WRIST] = np.array([0.0, 0.05, 0.0]) - wrist_half

    # Project into normalised [0, 1]^2 screen coordinates (y always grows downward).
    for idx in range(bo.LANDMARK_COUNT):
        depth = 2.0 + world[idx, 2]
        screen[idx, 0] = 0.5 + 0.75 * world[idx, 0] / depth
        screen[idx, 1] = 0.5 + 0.95 * world[idx, 1] / depth

    if y_up:
        # MediaPipe Y-up world build flips Y and Z relative to image_frame.
        world = world * np.array([1.0, -1.0, -1.0])

    return world, screen, vis


class _StubBody:
    def __init__(self, joints: dict[int, tuple[float, float, float]]):
        self._joints = joints

    def joint(self, kind: int):
        return self._joints.get(kind)


class BodyOrientationTests(unittest.TestCase):
    def test_octant_yaws_and_twist_are_recovered_across_both_y_conventions(self):
        for y_up in (False, True):
            for expected in (0.0, 45.0, 90.0, 135.0, 180.0, -135.0, -90.0, -45.0):
                pelvis_in = bo.wrap_degrees(expected - 18.0)
                head_in = bo.wrap_degrees(expected + 25.0)
                world, screen, vis = synthetic_pose(
                    expected, pelvis_yaw_deg=pelvis_in, head_yaw_deg=head_in, y_up=y_up
                )
                solved = bo.solve_pose_orientation(world, screen, vis)
                self.assertIsNotNone(solved)
                self.assertAlmostEqual(bo.delta_degrees(expected, solved.chest_yaw), 0.0, delta=2.0)
                self.assertAlmostEqual(
                    bo.delta_degrees(pelvis_in, solved.pelvis_yaw), 0.0, delta=2.0
                )
                self.assertAlmostEqual(bo.delta_degrees(head_in, solved.head_yaw), 0.0, delta=3.5)

    def test_front_back_hysteresis_prevents_chatter_around_90_degrees(self):
        # Approaching 90 deg from the front stays front-facing until > 98 deg.
        for angle, prev, expected_back in (
            (0.0, False, False),
            (89.0, False, False),
            (95.0, False, False),
            (102.0, False, True),
            (92.0, True, True),
            (85.0, True, True),
            (78.0, True, False),
        ):
            world, screen, vis = synthetic_pose(angle)
            solved = bo.solve_pose_orientation(world, screen, vis, previous_back_facing=prev)
            self.assertIsNotNone(solved)
            self.assertEqual(
                solved.back_facing,
                expected_back,
                f"angle={angle}, prev={prev}",
            )

    def test_continuous_360_spin_wraps_smoothly_across_180_without_jump(self):
        for direction in (1.0, -1.0):
            filt = bo._AngleFilter()
            dt = 1.0 / 30.0
            prev = None
            for step_idx in range(73):
                true_yaw = bo.wrap_degrees(direction * step_idx * 5.0)
                world, screen, vis = synthetic_pose(true_yaw)
                raw = bo.solve_pose_orientation(world, screen, vis)
                self.assertIsNotNone(raw)
                filtered = filt.step(raw.chest_yaw, dt)
                if prev is not None:
                    turn = bo.delta_degrees(prev, filtered)
                    self.assertLessEqual(abs(turn), 12.0)
                    # Turn sign matches physical spin direction throughout.
                    self.assertGreaterEqual(direction * turn, -0.05)
                prev = filtered
            self.assertAlmostEqual(bo.delta_degrees(0.0, prev), 0.0, delta=15.0)

    def test_single_frame_180_glitch_is_rejected_until_confirmed(self):
        filt = bo._AngleFilter()
        dt = 1.0 / 30.0
        for _ in range(5):
            filt.step(0.0, dt)
        # Single bad 180-deg flip must not flip the avatar.
        after_glitch = filt.step(178.0, dt)
        self.assertAlmostEqual(after_glitch, 0.0, delta=1.0)
        # Returning to 0 deg keeps it steady.
        self.assertAlmostEqual(filt.step(2.0, dt), 0.0, delta=2.0)
        # A genuinely sustained 180-deg pose (> 0.12 s) is accepted.
        accepted = 0.0
        for _ in range(6):
            accepted = filt.step(179.0, dt)
        self.assertGreater(abs(accepted), 170.0)

    def test_mirrored_input_maps_wrist_uv_back_into_selfie_feed_coordinates(self):
        world, screen, vis = synthetic_pose(0.0)
        unmirrored = bo.solve_pose_orientation(world, screen, vis, mirrored_input=False)
        mirrored = bo.solve_pose_orientation(world, screen, vis, mirrored_input=True)
        # In selfie-mirrored Astra/UVC feed at 0 deg, left wrist sits on left (u < 0.5).
        self.assertGreater(unmirrored.left_wrist_uv[0], 0.5)
        self.assertLess(mirrored.left_wrist_uv[0], 0.5)
        self.assertGreater(mirrored.right_wrist_uv[0], 0.5)

    def test_astra_side_swap_detects_front_assumed_back_skeleton(self):
        # Orbbec Astra places LeftShoulder(2) at x=-200 and RightShoulder(5) at x=+200
        # regardless of whether the person faces 0 deg or 180 deg.
        astra_front_assumed = _StubBody({2: (-200.0, 480.0, 2000.0), 5: (200.0, 480.0, 2000.0)})
        front_pose = bo.BodyOrientation(0.0, 0.0, 0.0, back_facing=False, confidence=0.9)
        back_pose = bo.BodyOrientation(180.0, 180.0, 180.0, back_facing=True, confidence=0.9)
        self.assertFalse(bo.is_astra_side_swapped(astra_front_assumed, front_pose))
        self.assertTrue(bo.is_astra_side_swapped(astra_front_assumed, back_pose))

        # If a skeleton already rotated its shoulders at 180 deg, it is NOT swapped.
        true_turned = _StubBody({2: (200.0, 480.0, 2000.0), 5: (-200.0, 480.0, 2000.0)})
        self.assertFalse(bo.is_astra_side_swapped(true_turned, back_pose))

    def test_profile_depth_sign_flip_with_occluded_far_ear_recovers_true_side(self):
        for expected_yaw, occluded_ear in ((85.0, bo.RIGHT_EAR), (-85.0, bo.LEFT_EAR)):
            world, screen, vis = synthetic_pose(expected_yaw)
            # Simulate monocular shoulder & hip Z-depth inversion near 90 deg profile
            # (which would otherwise report -expected_yaw, ~170 deg off) plus far-ear occlusion.
            world[bo.LEFT_SHOULDER, 2] *= -1.0
            world[bo.RIGHT_SHOULDER, 2] *= -1.0
            world[bo.LEFT_HIP, 2] *= -1.0
            world[bo.RIGHT_HIP, 2] *= -1.0
            vis[occluded_ear] = 0.04
            solved = bo.solve_pose_orientation(world, screen, vis)
            self.assertIsNotNone(solved)
            self.assertAlmostEqual(
                bo.delta_degrees(expected_yaw, solved.chest_yaw), 0.0, delta=6.0
            )
            self.assertAlmostEqual(
                bo.delta_degrees(expected_yaw, solved.pelvis_yaw), 0.0, delta=6.0
            )
            self.assertAlmostEqual(
                bo.delta_degrees(expected_yaw, solved.head_yaw), 0.0, delta=6.0
            )

    def test_pair_hands_with_pose_keeps_anatomical_hands_at_0_and_180(self):
        def make_hand(u: float, v: float, wrong_label: str) -> dict:
            scr = np.zeros((21, 2), dtype=np.float64)
            scr[skeleton.WRIST] = (u, v)
            return {"side": wrong_label, "screen": scr}

        # At 180 deg in a selfie-mirrored feed, anatomical right hand is on the left (u=0.28)
        # and anatomical left hand is on the right (u=0.72).
        world, screen, vis = synthetic_pose(180.0)
        pose_back = bo.solve_pose_orientation(world, screen, vis, mirrored_input=True)
        rw_u, rw_v = pose_back.right_wrist_uv
        lw_u, lw_v = pose_back.left_wrist_uv
        hands = [make_hand(rw_u, rw_v, "Left"), make_hand(lw_u, lw_v, "Right")]
        self.assertTrue(bo.pair_hands_with_pose(hands, pose_back))
        self.assertEqual(hands[0]["side"], "Right")
        self.assertEqual(hands[1]["side"], "Left")

    def test_real_pose_landmarker_distinguishes_front_and_back_views(self):
        model = bo.resolve_pose_model()
        repo = Path(__file__).resolve().parents[3]
        front_img = repo / "data" / "avatars" / "experiments" / "mizore-local-turn-20261024.png"
        back_img = repo / "data" / "avatars" / "experiments" / "mizore-tripo-back-20261024.png"
        if model is None or bo.cv2 is None or not front_img.is_file() or not back_img.is_file():
            self.skipTest("MediaPipe pose model or reference images not present")

        # Each comparison board has three character viewports; crop the single-character
        # viewport on the right ([320:820, 840:1230]) and selfie-mirror like UvcFeed.
        front_bgr = bo.cv2.imread(str(front_img))[320:820, 840:1230]
        back_bgr = bo.cv2.imread(str(back_img))[320:820, 840:1230]
        front_rgb = np.ascontiguousarray(front_bgr[:, ::-1, ::-1])
        back_rgb = np.ascontiguousarray(back_bgr[:, ::-1, ::-1])

        with bo.BodyOrientationTracker(
            model_path=model, pose_every=1, mirrored_feed=True
        ) as tracker:
            front_pose, fresh = tracker.update(front_rgb, 1.0, 1000)
            self.assertTrue(fresh)
            self.assertIsNotNone(front_pose)
            self.assertFalse(front_pose.back_facing)
            self.assertLess(abs(front_pose.chest_yaw), 35.0)

        with bo.BodyOrientationTracker(
            model_path=model, pose_every=1, mirrored_feed=True
        ) as tracker:
            back_pose, fresh = tracker.update(back_rgb, 1.0, 1000)
            self.assertTrue(fresh)
            self.assertIsNotNone(back_pose)
            self.assertTrue(back_pose.back_facing)
            self.assertGreater(abs(back_pose.chest_yaw), 145.0)


if __name__ == "__main__":
    unittest.main()
