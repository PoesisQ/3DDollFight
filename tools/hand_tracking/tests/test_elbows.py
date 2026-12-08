"""Tests for the drawn arm: where the elbow goes, and why it does not jump.

The case these come from. On the 2026-11-28 P1 recording, with both palms held
in front of the chest, the body tracker put the left elbow 25 px from the wrist
- straight down from the shoulder, inside the ribcage - so a drawn arm was a
stub that disappeared into the torso. Deriving the elbow from two circles at the
learned bone lengths fixed that and broke the 18:44 recording instead: there the
elbow was drawn 160 px from the shoulder, out in the doorway beside the person,
while the real one was 115 px away. Both of those were attempts to *recover* an
elbow the body tracker had got wrong.

On 2026-11-29 the failure moved: with both palms on the belly the tracker put
the elbow and the wrist together at the hip, so the arm was drawn as one
straight line down the side of the body and the measured hand hung in front of
it, attached to nothing. Holding the last good elbow was what made that flicker.

What is tested here is the rule that replaces all of it: the elbow is placed on
the upper arm - a fixed fraction of the torso, which barely foreshortens - and
the body tracker's own elbow is blended in only as far as its length is
plausible for this body. Nothing is held, so nothing expires, so nothing jumps.
"""

from __future__ import annotations

import sys
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

import run  # noqa: E402

KNUCKLE = 9  # skeleton.MIDDLE_MCP


def torso(centre=410.0):
    """A standing body, chest at y=182 and hips at y=455, so the torso is 273 px.

    ``0.45 * 273`` makes the upper arm 122.85 px - the number the arm tests below
    lean on. The joints are the ones the rule actually reads: chest 1, shoulders
    2/5, hips 10/13.
    """
    return {
        0: (centre, 120.0),
        18: (centre, 165.0),
        1: (centre, 182.0),
        2: (centre - 55.0, 208.0),
        5: (centre + 55.0, 208.0),
        8: (centre, 300.0),
        9: (centre, 330.0),
        10: (centre - 60.0, 455.0),
        13: (centre + 60.0, 455.0),
    }


def arms(joints=None):
    """The torso plus whatever arm joints a test wants to add."""
    points = torso()
    if joints:
        points.update(joints)
    return points


class ReachBody:
    session = "reach"
    body_id = 7

    def __init__(self, joints):
        self.joints = joints

    def is_fresh(self):
        return True

    def joint(self, kind, min_status=1):
        status, point = self.joints.get(kind, (0, None))
        return point if status >= min_status else None


class ElbowTest(unittest.TestCase):
    def setUp(self) -> None:
        self.solver = run.ArmSolver()

    def solve(self, points, measured=frozenset(), aims=None, now=0.0):
        drawn, _held = self.solver.solve(points, measured, aims=aims, centre_x=410.0, now=now)
        return drawn

    def test_forward_reach_with_hidden_elbow_stays_on_the_short_projected_arm(self):
        for shoulder, elbow, wrist, _ in run.ARMS:
            for confidence in (0, 1):
                with self.subTest(wrist=wrist, confidence=confidence):
                    self.solver.reset()
                    body = ReachBody(
                        {
                            shoulder: (2, (0, 0, 1800)),
                            wrist: (2, (20, 5, 1250)),
                            elbow: (confidence, (0, -280, 1800)),
                        }
                    )
                    points = torso()
                    sx, sy = points[shoulder]
                    points.update({elbow: (sx, sy + 100), wrist: (sx + 12, sy - 3)})
                    hints = self.solver.forward_reaches(body, [])
                    weight, dz = hints[wrist]
                    self.assertAlmostEqual(weight, 1250 / (1800 + 1250))
                    self.assertEqual(dz, 550)
                    drawn, estimated = self.solver.solve(
                        points, set(), now=1, forward_reaches=hints
                    )
                    self.assertAlmostEqual(drawn[elbow][0], sx + 12 * weight)
                    self.assertAlmostEqual(drawn[elbow][1], sy - 3 * weight)
                    self.assertIn(elbow, estimated)

    def test_forward_hint_requires_same_body_measured_wrist_and_an_unreliable_elbow(self):
        body = ReachBody({2: (2, (0, 0, 1800)), 16: (1, (0, 0, 1250))})
        surface = dict(
            side="Left",
            wrist=[0, 0, 1250],
            wristDepthMeasured=True,
            wristBodyId=7,
            wristBodySession="reach",
        )
        self.assertIn(16, self.solver.forward_reaches(body, [surface]))
        for overrides in (
            dict(wristDepthMeasured=False),
            dict(wristBodyId=8),
            dict(wristBodySession="other"),
            dict(held=True),
        ):
            self.assertFalse(self.solver.forward_reaches(body, [{**surface, **overrides}]))
        body.joints[16] = 2, (550, 0, 1800)
        self.assertFalse(self.solver.forward_reaches(body, []))
        body.joints.update({16: (2, (0, 0, 1250)), 3: (2, (10, 10, 1518))})
        self.assertFalse(self.solver.forward_reaches(body, []))

    def test_forward_hint_pairs_swapped_astra_arm_with_anatomical_hand_when_back_facing(self):
        # When back-facing, Astra's LeftShoulder(2)/LeftWrist(16) sits on the player's
        # anatomical Right arm, while hand["side"] carries the anatomical "Right" label.
        body = ReachBody({2: (2, (0, 0, 1800)), 16: (1, (0, 0, 1250))})
        right_surface = dict(
            side="Right",
            wrist=[0, 0, 1250],
            wristDepthMeasured=True,
            wristBodyId=7,
            wristBodySession="reach",
        )
        self.assertFalse(self.solver.forward_reaches(body, [right_surface], swapped=False))
        self.assertIn(16, self.solver.forward_reaches(body, [right_surface], swapped=True))

    def test_a_hand_on_the_belly_puts_the_elbow_on_the_upper_arm(self):
        # The body tracker collapsed both arms onto the hips: elbow straight
        # below the shoulder, 162 px away where the arm is 123 px long. The
        # palms are measured on the belly. The drawn elbow has to be on the
        # upper arm, hanging, at (343, 330) - not at the hip.
        points = arms(
            {3: (355.0, 370.0), 6: (465.0, 370.0), 16: (390.0, 290.0), 17: (430.0, 290.0)}
        )
        drawn = self.solve(points, frozenset({16, 17}))
        self.assertAlmostEqual(drawn[3][0], 343.9, delta=1.5)
        self.assertAlmostEqual(drawn[3][1], 333.8, delta=1.5)
        self.assertAlmostEqual(drawn[6][0], 476.1, delta=1.5)
        self.assertAlmostEqual(drawn[6][1], 333.8, delta=1.5)

    def test_a_hanging_arm_keeps_the_body_elbow(self):
        # Nothing is wrong with this arm: the elbow is 124 px from the shoulder
        # on a 123 px bone, so all of it is kept and the drawn one is the
        # sensor's own, not a placement that happens to be near it.
        points = arms(
            {3: (355.0, 332.0), 6: (465.0, 332.0), 16: (352.0, 392.0), 17: (468.0, 392.0)}
        )
        drawn = self.solve(points, frozenset({16, 17}))
        self.assertAlmostEqual(drawn[3][0], 354.9, delta=1.0)
        self.assertAlmostEqual(drawn[3][1], 332.0, delta=1.0)

    def test_a_t_pose_keeps_the_body_elbow(self):
        # Arm out to the side: the shoulder-wrist span is a whole arm, so the
        # placement swings the upper arm out with it and lands on the body's
        # elbow too. Two answers agreeing is why a T-pose does not flicker.
        points = arms(
            {3: (232.0, 208.0), 6: (588.0, 208.0), 16: (122.0, 208.0), 17: (698.0, 208.0)}
        )
        drawn = self.solve(points, frozenset({16, 17}))
        self.assertAlmostEqual(drawn[3][0], 232.0, delta=1.5)
        self.assertAlmostEqual(drawn[3][1], 208.0, delta=1.5)

    def test_an_elbow_solved_out_past_the_body_is_refused(self):
        # 155 px from the shoulder on a 123 px bone, out at shoulder height while
        # the wrist hangs below it: the model answered a joint it could not see.
        # Length alone leaves it a quarter weight, and a quarter of that elbow is
        # an arm pointing sideways; the position test refuses it outright, so
        # the drawn elbow is the placed one.
        points = arms({3: (200.0, 208.0), 16: (355.0, 331.0)})
        drawn = self.solve(points, frozenset({16}))
        self.assertAlmostEqual(drawn[3][0], 346.2, delta=1.0)
        self.assertAlmostEqual(drawn[3][1], 330.4, delta=1.0)

    def test_a_t_pose_elbow_on_a_folded_arm_is_refused(self):
        # The failure the length test cannot see: an elbow exactly one upper arm
        # from the shoulder, so its length is perfect, but pointing out to the
        # side while the palm is on the belly. Drawing it is the arm that swings
        # out through the room whenever the hand comes in.
        points = arms({3: (232.0, 208.0), 16: (390.0, 290.0)})
        drawn = self.solve(points, frozenset({16}))
        self.assertAlmostEqual(drawn[3][0], 342.8, delta=1.5)
        self.assertAlmostEqual(drawn[3][1], 330.2, delta=1.5)

    def test_a_body_elbow_with_an_impossible_forearm_is_refused(self):
        # Upper arm the right length, but the wrist lands 40 px from the elbow:
        # a third of the forearm it should have. The upper arm looks fine, so
        # the length test alone would keep it; the forearm ratio is what catches
        # it, and the placed elbow is drawn instead.
        points = arms({3: (355.0, 330.0), 16: (355.0, 290.0)})
        drawn = self.solve(points, frozenset({16}))
        self.assertAlmostEqual(drawn[3][0], 342.8, delta=1.5)
        self.assertAlmostEqual(drawn[3][1], 330.2, delta=1.5)

    def test_nothing_is_invented_without_a_torso(self):
        # No hip or chest joints, so there is no ruler and no placement: the
        # body's own elbow is drawn unchanged.
        points = {2: (260.0, 100.0), 3: (262.0, 150.0), 16: (250.0, 190.0)}
        drawn = self.solve(points, frozenset({16}))
        self.assertEqual(drawn[3], (262.0, 150.0))

    def test_a_dropped_palm_does_not_move_the_arm(self):
        # The palm tracker loses the hand for a frame and the body model answers
        # with a wrist at the hip. Keeping the measured wrist is what stops the
        # arm from snapping there and back - the flicker.
        points = arms({3: (355.0, 370.0), 6: (465.0, 370.0), 16: (390.0, 290.0)})
        self.solve(points, frozenset({16}), now=0.0)
        lost = arms({3: (355.0, 370.0), 6: (465.0, 370.0), 16: (352.0, 392.0)})
        drawn = self.solve(lost, frozenset(), now=0.03)
        self.assertAlmostEqual(drawn[16][0], 390.0, delta=1.0)
        self.assertAlmostEqual(drawn[3][1], 333.8, delta=1.0)

    def test_a_hand_lost_mid_swing_keeps_travelling(self):
        # The case a still hold cannot answer: the palm tracker loses the hand
        # for three frames while it is crossing the body at 40 px a frame. A
        # wrist that stops where it was last seen is 120 px behind the hand and
        # reads as an arm that will not keep up; carried on at the speed it was
        # measured at, it lands within a frame of the hand.
        dt = 1 / 16
        step = 40.0
        for i in range(4):
            moving = arms({3: (355.0, 370.0), 16: (300.0 + step * i, 300.0)})
            self.solve(moving, frozenset({16}), now=i * dt)
        lost = arms({3: (355.0, 370.0), 16: (352.0, 392.0)})
        drawn = self.solve(lost, frozenset(), now=4 * dt)
        self.assertGreater(drawn[16][0], 300.0 + step * 3.5)
        self.assertLess(drawn[16][0], 300.0 + step * 4.6)

    def test_a_hand_at_rest_does_not_drift(self):
        # Landmark noise on a still hand is not travel. Carried on, it would
        # walk the arm off the hand a frame at a time.
        dt = 1 / 16
        for i, jitter in enumerate((0.0, 2.0, -1.5, 1.0, -2.0)):
            still = arms({3: (355.0, 370.0), 16: (300.0 + jitter, 300.0)})
            self.solve(still, frozenset({16}), now=i * dt)
        lost = arms({3: (355.0, 370.0), 16: (352.0, 392.0)})
        drawn = self.solve(lost, frozenset(), now=5 * dt)
        self.assertAlmostEqual(drawn[16][0], 300.0, delta=4.0)

    def test_the_hand_joint_sits_in_the_palm(self):
        # The hand joint goes where the measured palm is, not where the body
        # model leaves it: left at the default pose by the hip it drew a second
        # arm from the wrist down to the hip.
        points = arms({3: (355.0, 370.0), 16: (390.0, 290.0), 4: (352.0, 400.0)})
        drawn = self.solve(points, frozenset({16}), aims={16: (-0.673, 0.740, 29.7)})
        self.assertLess(drawn[4][1], 290.0)
        self.assertGreater(drawn[4][0], 390.0)

    def test_a_hand_left_by_the_hip_is_dropped(self):
        # No palm to put it in, and it is 115 px from a 62 px forearm: that is
        # the extra arm-shaped line, so it goes.
        points = arms({3: (355.0, 370.0), 16: (390.0, 290.0), 4: (352.0, 400.0)})
        drawn = self.solve(points, frozenset({16}))
        self.assertNotIn(4, drawn)

    def test_a_moving_hand_is_followed_without_a_jump(self):
        # Two frames of a hand on the belly moving 2 px. The drawn wrist has to
        # move with it, and almost all the way - a filter that lags is an arm
        # that arrives after the hand it belongs to.
        points = arms({3: (355.0, 370.0), 16: (390.0, 290.0)})
        first = self.solve(points, frozenset({16}), now=0.0)[16]
        moved = arms({3: (355.0, 370.0), 16: (392.0, 292.0)})
        second = self.solve(moved, frozenset({16}), now=1 / 30)[16]
        self.assertGreater(second[0], first[0])
        self.assertLess(abs(second[0] - 392.0), 2.0)

    def test_missing_joints_do_not_raise(self):
        solver = run.ArmSolver()
        self.assertEqual(solver.solve({}, frozenset()), ({}, frozenset()))
        self.assertEqual(solver.solve({2: (1.0, 2.0)}, frozenset()), ({2: (1.0, 2.0)}, frozenset()))


class WristFromPalmTest(unittest.TestCase):
    @staticmethod
    def hand(wrist, knuckle, count=21):
        """21 landmarks, all on ``wrist`` except the middle knuckle."""
        screen = [wrist] * count
        screen[KNUCKLE] = knuckle
        return {"screen": screen}

    def test_a_palm_claims_its_wrist_without_an_elbow(self):
        points = {2: (260.0, 100.0), 5: (340.0, 100.0)}
        hands = [self.hand((0.4, 0.2), (0.4, 0.25))]  # wrist (256, 96)
        drawn, _stale, measured, _aims = run.wrists_from_palms(points, frozenset(), hands, 640, 480)
        self.assertEqual(measured, frozenset({16}))
        self.assertAlmostEqual(drawn[16][0], 256.0, places=6)
        self.assertAlmostEqual(drawn[16][1], 96.0, places=6)
        self.assertNotIn(17, drawn)

    def test_the_aim_runs_from_the_knuckles_to_the_wrist(self):
        points = {2: (260.0, 100.0), 5: (340.0, 100.0)}
        hands = [self.hand((0.4, 0.5), (0.4, 0.45))]  # wrist (256,240), knuckle (256,216)
        *_rest, aims = run.wrists_from_palms(points, frozenset(), hands, 640, 480)
        self.assertIn(16, aims)
        dx, dy, palm = aims[16]
        self.assertAlmostEqual(dx, 0.0, places=6)
        self.assertAlmostEqual(dy, 1.0, places=6)
        self.assertAlmostEqual(palm, 24.0, places=6)

    def test_a_palm_pointing_at_the_lens_has_no_aim(self):
        # Wrist and knuckle 6 px apart: the hand is face on, so the vector has
        # collapsed and cannot say which way the forearm runs.
        points = {2: (260.0, 100.0), 5: (340.0, 100.0)}
        hands = [self.hand((0.4, 0.5), (0.41, 0.5))]
        _drawn, _stale, measured, aims = run.wrists_from_palms(points, frozenset(), hands, 640, 480)
        self.assertEqual(measured, frozenset({16}))
        self.assertNotIn(16, aims)

    def test_each_palm_takes_the_arm_it_is_nearest(self):
        points = {2: (260.0, 100.0), 5: (340.0, 100.0)}
        hands = [
            self.hand((0.55, 0.5), (0.55, 0.45)),
            self.hand((0.35, 0.5), (0.35, 0.45)),
        ]
        drawn, _stale, measured, _aims = run.wrists_from_palms(points, frozenset(), hands, 640, 480)
        self.assertEqual(measured, frozenset({16, 17}))
        self.assertLess(drawn[16][0], 300.0)
        self.assertGreater(drawn[17][0], 300.0)

    def test_a_palm_far_from_both_arms_is_someone_else(self):
        points = {2: (260.0, 100.0), 5: (340.0, 100.0)}
        hands = [self.hand((0.95, 0.95), (0.95, 0.9))]  # (608, 456)
        drawn, _stale, measured, _aims = run.wrists_from_palms(points, frozenset(), hands, 640, 480)
        self.assertEqual(measured, frozenset())
        self.assertNotIn(16, drawn)

    def test_a_palm_is_judged_in_body_pixels_not_screen_pixels(self):
        # The 11-29 10:10 recording: the player fills the frame, so the hanging
        # wrist is 285 px from its shoulder. The 220 px this used to allow is
        # what the same arm spans at two metres, so every palm was refused and
        # the arm was drawn to the body model's wrist instead - the arm that
        # would not keep up with a swing.
        points = {
            1: (410.0, 100.0),
            2: (310.0, 140.0),
            5: (510.0, 140.0),
            10: (340.0, 500.0),
            13: (480.0, 500.0),
        }
        hands = [self.hand((0.576, 0.879), (0.60, 0.86))]  # wrist (369, 422)
        drawn, _stale, measured, _aims = run.wrists_from_palms(points, frozenset(), hands, 640, 480)
        self.assertEqual(measured, frozenset({16}))
        self.assertAlmostEqual(drawn[16][0], 368.64, places=6)
        self.assertAlmostEqual(drawn[16][1], 421.92, places=6)

    def test_a_lone_right_hand_is_not_put_on_the_left_arm(self):
        # Both elbows are folded onto the chest, 20 px apart, so an elbow-based
        # choice hands the right palm to the left arm when the left hand is not
        # detected. The shoulder is what tells the two arms apart.
        points = {
            2: (260.0, 100.0),
            5: (340.0, 100.0),
            3: (316.0, 255.0),
            6: (322.0, 255.0),
        }
        hands = [self.hand((0.55, 0.55), (0.55, 0.5))]  # (352, 264)
        drawn, _stale, measured, _aims = run.wrists_from_palms(points, frozenset(), hands, 640, 480)
        self.assertEqual(measured, frozenset({17}))
        self.assertNotIn(16, drawn)
        self.assertAlmostEqual(drawn[17][0], 352.0, places=6)


if __name__ == "__main__":
    unittest.main()
