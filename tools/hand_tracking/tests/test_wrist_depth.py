"""Exercise the native depth packet and the wrist fallback at the tracker boundary."""

import json
import socket
import sys
import unittest
from pathlib import Path
from types import SimpleNamespace

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import protocol  # noqa: E402
from wrist_depth import COUNT, GRID, HEADER, Calibration, WristDepthFeed, pose_rays  # noqa: E402


class Body:
    session = "P1-session"
    body_id = 7

    def __init__(self):
        self.elbow = (0, -50, 1400)
        self.elbow_status = 2

    def joint(self, kind, min_status=1):
        if kind == 3:
            return self.elbow if self.elbow_status >= min_status else None
        return {16: (0, 0, 1500), 2: (-100, 0, 1610)}.get(kind)


def packet(stamp, z=1500, owner=7, session=b"P1-session", mixed=False):
    intr = (500.0, 500.0, 319.5, 239.5)
    params = (*intr, *intr, *np.eye(3).ravel(), 0.0, 0.0, 0.0, *np.zeros(10))
    header = HEADER.pack(b"DFW1", 640, 480, stamp, session, 1, 500.0, -500.0, 319.5, 239.5, *params)
    depth = np.full(GRID, z, dtype="<u2")
    ids = np.full(GRID, owner, np.uint8)
    if mixed:
        ids[:, ::2] = 9
    return header + depth.tobytes() + ids.tobytes()


class WristDepthTests(unittest.TestCase):
    def setUp(self):
        self.feed = WristDepthFeed(0)
        self.addCleanup(self.feed.close)
        self.sender = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
        self.addCleanup(self.sender.close)
        self.body = Body()
        self.hand = {"screen": np.zeros((21, 2))}
        self.hand["screen"][[0, 5, 9, 13, 17]] = np.array(
            [[319.5, 239.5], [299, 214], [312, 208], [325, 207], [340, 214]]
        ) / (640, 480)

    def send(self, data):
        self.sender.sendto(data, self.feed.socket.getsockname())

    def sample(self, stamp, status=2, **kwargs):
        self.send(packet(stamp, **kwargs))
        frame = self.feed.nearest(stamp, self.body.session, self.body.body_id)
        return self.feed.measure(frame, self.hand, "Left", self.body, status, stamp)

    def reference(self):
        self.assertIsNone(self.sample(1000))
        self.assertIsNone(self.sample(1050))

    def test_forward_reach_uses_the_same_persons_new_surface_depth(self):
        self.reference()
        for t, z in [(1100, 1400), (1250, 1190), (1450, 1250), (1700, 1330), (1900, 1420)]:
            np.testing.assert_allclose(self.sample(t, status=0, z=z), [0, 0, z], atol=0.01)
        self.assertIsNone(self.sample(1950, status=2))

    def test_rejects_occlusion_other_people_and_out_of_reach_depth(self):
        self.reference()
        for kw in (dict(owner=0), dict(owner=8), dict(mixed=True), dict(z=0), dict(z=3300)):
            with self.subTest(kw=kw):
                self.assertIsNone(self.sample(1100, status=1, **kw))

    def test_forward_palm_survives_a_stale_inferred_elbow_but_respects_a_tracked_one(self):
        self.reference()
        self.body.elbow = (0, -300, 1620)
        self.assertIsNone(self.sample(1250, status=0, z=1080))
        self.body.elbow_status = 1
        np.testing.assert_allclose(self.sample(1300, status=0, z=1080), [0, 0, 1080], atol=0.01)

    def test_requires_recent_repeated_alignment_and_resets_on_person_change(self):
        self.assertIsNone(self.sample(1000))
        self.assertIsNone(self.sample(1050, status=0))
        self.assertIsNone(self.sample(1100))
        self.assertIsNone(self.sample(1800, status=0))
        self.reference()
        self.body.body_id = 8
        self.assertIsNone(self.sample(1100, status=0, owner=8))

    def test_packet_from_another_camera_stale_frame_or_invalid_packet_is_ignored(self):
        self.send(packet(1000, session=b"P2-session"))
        self.send(packet(700))
        self.send(b"DFW1")
        self.assertIsNone(self.feed.nearest(1000, self.body.session, self.body.body_id))

    def test_scene_coverage_separates_edge_returns_from_center_without_a_person(self):
        data = bytearray(packet(1000, z=0, owner=0))
        grid = np.frombuffer(data, "<u2", GRID[0] * GRID[1], HEADER.size).reshape(GRID)
        grid[:, :40] = 640
        self.send(data)
        frame = self.feed.nearest(1000, self.body.session, 0)
        self.assertEqual(frame.range_coverage(), (0.25, 0.0))

        data = bytearray(packet(1100, z=1700, owner=0))
        self.send(data)
        frame = self.feed.nearest(1100, self.body.session, 0)
        self.assertEqual(frame.range_coverage(), (1.0, 1.0))

    def test_blank_depth_requires_fresh_continuous_frames_from_the_same_camera(self):
        def observe(stamp, session=b"P1-session", z=0):
            self.send(packet(stamp, session=session, z=z, owner=0))
            self.feed.nearest(stamp, session.decode(), 0)
            return self.feed.blank_depth(stamp)

        for t in range(1000, 2000, 100):
            self.assertFalse(observe(t))
        self.assertTrue(observe(2000))
        self.assertFalse(self.feed.blank_depth(2200))
        self.assertFalse(observe(2400))
        for t in range(2500, 3400, 100):
            observe(t)
        self.assertTrue(observe(3400))
        self.assertFalse(observe(3450, z=1400))
        for t in range(3500, 4500, 100):
            observe(t)
        self.assertTrue(observe(4500))
        self.assertFalse(observe(4550, session=b"new-camera"))

    def test_abrupt_jump_is_rejected_without_poisoning_the_next_sample(self):
        self.reference()
        self.assertIsNone(self.sample(1060, status=1, z=1100))
        np.testing.assert_allclose(self.sample(1100, status=1, z=1420), [0, 0, 1420], atol=0.01)

    def test_mixed_depth_layers_of_the_same_body_are_ambiguous(self):
        self.reference()
        data = bytearray(packet(1100))
        depth = np.frombuffer(data, "<u2", count=GRID[0] * GRID[1], offset=HEADER.size).reshape(
            GRID
        )
        depth[:, ::2] = 1200
        self.send(data)
        frame = self.feed.nearest(1100, self.body.session, self.body.body_id)
        self.assertIsNone(self.feed.measure(frame, self.hand, "Left", self.body, 0, 1100))

    def test_astra_and_colour_round_trip_including_baseline_and_mirroring(self):
        values = (
            580,
            -580,
            320,
            240,
            579,
            578,
            316,
            244,
            544,
            544,
            319,
            238,
            *np.eye(3).ravel(),
            -25.0,
            0.3,
            -1.0,
            *(0.03, -0.02, 0.001, 0.001, 0.0) * 2,
        )
        for mirror in (0, 1):
            calibration = Calibration(mirror, values)
            for world in ((-210.0, 115.0, 810.0), (300.0, -130.0, 1900.0)):
                uv = calibration.project_world(world)
                np.testing.assert_allclose(calibration.world_at(uv, world[2]), world, atol=0.01)

    def test_pose_ray_corrects_only_a_registered_same_person_weak_joint(self):
        self.send(packet(1000))
        frame = self.feed.nearest(1000, self.body.session, self.body.body_id)
        positions = {2: (-170, 130, 1500), 5: (170, 130, 1500), 3: (-390, -40, 1500)}
        status = {2: 2, 5: 2, 3: 1}
        person = {}
        body = SimpleNamespace(
            session="P1-session",
            body_id=7,
            body=person,
            updated_at=1.010,
            frame={"sequence": 27, "timestampMs": 932},
            tracked_bodies=lambda: [person],
            joint=lambda k, min_status=1: positions[k] if status.get(k, 0) >= min_status else None,
        )
        landmarks = [None] * 33
        corrected = (-220, -60, 1500)
        size = np.array([640, 480])
        crop_offset = np.array([7, 3])
        for kind, world in ((11, positions[2]), (12, positions[5]), (13, corrected)):
            landmarks[kind] = tuple((frame.calibration.project_world(world) + crop_offset) / size)
        pose = SimpleNamespace(held=False, landmarks_uv=landmarks)
        rays = pose_rays(frame, body, pose, False, 1000)
        msg = json.loads(protocol.encode("hands", 1, 1018, [], pose_rays=rays))
        matched = msg["poseRays"]
        self.assertEqual(
            [matched[k] for k in ("bodySession", "bodyId", "bodySequence", "bodyTimestampMs")],
            ["P1-session", 7, 27, 932],
        )
        self.assertEqual(len(matched["joints"]), 1)
        ray = matched["joints"][0]
        self.assertEqual(ray["type"], 3)
        for depth in (1100, 1900):
            xy = np.array([ray["x"], ray["y"]]) + (depth - 1500) * np.array([ray["dx"], ray["dy"]])
            uv = frame.calibration.project_world((*xy, depth)) + crop_offset
            np.testing.assert_allclose(uv, size * landmarks[13], atol=0.01)
        self.assertIsNone(pose_rays(frame, body, pose, False, 1070))
        status[3] = 2
        self.assertIsNone(pose_rays(frame, body, pose, False, 1000))
        status[3] = 1
        self.assertIsNone(pose_rays(frame, body, pose, True, 1000))
        for left, right in [(11, 12), (13, 14)]:
            landmarks[left], landmarks[right] = landmarks[right], landmarks[left]
        self.assertEqual(pose_rays(frame, body, pose, True, 1000)["joints"][0]["type"], 3)
        pose.held = True
        self.assertIsNone(pose_rays(frame, body, pose, True, 1000))
        pose.held = False
        body.body_id = 8
        self.assertIsNone(pose_rays(frame, body, pose, True, 1000))

    def test_native_ankle_range_corrects_depth_only_error_and_missing_sdk_foot(self):
        self.send(packet(1000))
        reference = self.feed.nearest(1000, self.body.session, 7)
        cal = reference.calibration
        positions = {
            2: (-170, 180, 1850),
            5: (170, 180, 1850),
            11: (-120, -180, 1850),
            14: (120, -180, 1850),
            15: (120, -565, 1850),
        }
        foot = np.array([-255.0, -340.0, 1520.0])
        landmarks = [None] * 33
        for landmark, point in (
            (11, positions[2]),
            (12, positions[5]),
            (25, positions[11]),
            (27, foot),
        ):
            landmarks[landmark] = cal.project_world(point) / [640, 480]
        wrong = cal.world_at(cal.project_world(foot), 2150)
        status = dict.fromkeys(positions, 2)
        person = {}
        body = SimpleNamespace(
            body_id=7,
            session=self.body.session,
            body=person,
            tracked_bodies=lambda: [person],
            updated_at=1.06,
            joint=lambda j, min_status=1: positions[j] if status.get(j, 0) >= min_status else None,
            frame={"sequence": 29, "timestampMs": 950},
        )
        pose = SimpleNamespace(held=False, landmarks_uv=landmarks)
        for stamp, owner, level, sdk_foot, expected in (
            (1060, 7, 1, wrong, True),
            (1090, 7, 0, wrong, True),
            (1120, 7, 2, wrong, True),
            (1130, 9, 2, wrong, False),
            (1150, 9, 1, wrong, False),
            (1180, 7, 2, foot, True),
            (1210, 9, 2, foot, False),
        ):
            positions[12] = sdk_foot
            data = bytearray(packet(stamp, z=0, owner=0))
            grid = np.frombuffer(data, "<u2", COUNT, HEADER.size).reshape(GRID)
            ids = np.frombuffer(data, np.uint8, COUNT, HEADER.size + 2 * COUNT).reshape(GRID)
            for p in np.linspace(positions[11], foot, 30):
                x, y = (cal.project_world(p) / 4).astype(int)
                grid[y - 2 : y + 3, x - 2 : x + 3] = round(p[2])
                ids[y - 2 : y + 3, x - 2 : x + 3] = owner
            self.send(data)
            frame = self.feed.nearest(stamp, self.body.session, 7)
            body.updated_at = stamp / 1000
            status[12] = level
            result = pose_rays(frame, body, pose, False, stamp)
            if expected:
                self.assertEqual(result["rangeStampMs"], stamp)
                self.assertEqual(result["joints"][0]["type"], 12)
                self.assertAlmostEqual(result["joints"][0]["depthMm"], foot[2], delta=20)
                self.assertIsNone(pose_rays(frame, body, pose, False, stamp + 49))
            else:
                self.assertIsNone(result)


if __name__ == "__main__":
    unittest.main()
