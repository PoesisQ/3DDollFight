"""Failure cases specific to a missing SDK body and a dual camera station."""

import sys
from dataclasses import replace
from pathlib import Path
from types import SimpleNamespace

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from body_orientation import BodyOrientation, BodyOrientationTracker  # noqa: E402
from rgb_recovery import BodyRecovery, usable_native_torso  # noqa: E402


class Feed:
    def __init__(self):
        self.session = "second-camera"
        self.body_id = 0
        self.native = []
        self.updated_at = 0

    def is_fresh(self):
        return True

    def tracked_bodies(self):
        return self.native

    def joint(self, _):
        return (0, 0, 2000)


def visible_person(count=1, hide=()):
    model = np.zeros((33, 3))
    model[[0, 7, 8]] = [[0, -0.63, -0.05], [0.07, -0.61, 0], [-0.07, -0.61, 0]]
    for sign, side in ((1, 0), (-1, 1)):
        for i, xyz in (
            (11, (0.19, -0.45, 0)),
            (13, (0.43, -0.45, -0.03)),
            (15, (0.63, -0.45, -0.04)),
            (19, (0.7, -0.45, -0.05)),
            (23, (0.12, 0, 0)),
            (25, (0.13, 0.38, 0)),
            (27, (0.11, 0.75, 0.05)),
        ):
            model[i + side] = [sign * xyz[0], xyz[1], xyz[2]]
    uv = model[:, :2] * 545 / (2 + model[:, 2, None]) + [319.5, 239.5]
    uv[:, 0] = 639 - uv[:, 0]
    norm = tuple(None if i in hide else tuple(p / [640, 480]) for i, p in enumerate(uv))
    return BodyOrientation(
        0, 0, 0, False, 0.99, landmarks_uv=norm, landmarks_world=tuple(model), person_count=count
    )


def step(track, feed, pose, stamp, frame=None):
    feed.updated_at = stamp / 1000
    feed.frame = dict(
        version=1,
        session=feed.session,
        sequence=int(stamp),
        timestampMs=int(stamp),
        sourceFrame=int(stamp),
        units="mm",
        simulated=False,
    )
    return track.update(feed, pose, True, frame, None, stamp)


def depth_surface(foreground):
    yy, xx = np.mgrid[2:480:4, 2:640:4]
    # Flat walls have no depth evidence that the torso belongs to the RGB pose.
    z = np.full_like(xx, 2000, np.uint16)
    if foreground:
        z[(xx < 250) | (xx > 390)] = 2900
    return SimpleNamespace(
        _project_surface=lambda: (np.column_stack((xx.ravel(), yy.ravel())), z.ravel(), None)
    )


def test_recovery_uses_fresh_pose_and_inferred_range():
    track, feed, pose = BodyRecovery(), Feed(), visible_person(hide=(27,))
    assert step(track, feed, pose, 0) is None
    assert step(track, feed, pose, 50) is None
    packet = step(track, feed, pose, 100)
    body = packet["bodies"][0]
    assert packet["session"] == feed.session and packet["sequence"] == 100
    assert body["rgbRecovered"] and not body["rootDepthMeasured"]
    assert body["joints"][12]["status"] == 0
    assert body["joints"][9]["status"] == 1
    assert body["joints"][2]["position"]["x"] < body["joints"][5]["position"]["x"]
    assert track.preview(290) is None
    assert track.update(feed, pose, True, None, None, 310) is None
    native = {**body, "id": 23, "joints": [{**j, "status": 2} for j in body["joints"]]}
    assert usable_native_torso(native)
    feed.native = [native]
    assert step(track, feed, pose, 320) is None and track.preview(320) is None


def test_nominal_native_id_with_no_usable_torso_enables_recovery():
    track, feed, pose = BodyRecovery(), Feed(), visible_person()
    feed.native = [{"id": 7, "status": 2, "joints": []}]
    for stamp in (20, 80, 145):
        packet = step(track, feed, pose, stamp)
    assert packet["bodies"][0]["rgbRecovered"]


def test_camera_switching_native_subject_reacquires_even_at_the_same_pixel():
    track, feed, pose = BodyRecovery(), Feed(), visible_person()
    feed.body_id = 7
    for stamp in (0, 60, 130):
        original = step(track, feed, pose, stamp)
    feed.body_id = 8
    assert step(track, feed, pose, 170) is None
    assert step(track, feed, pose, 220) is None
    new = step(track, feed, pose, 270)
    assert new["bodies"][0]["id"] != original["bodies"][0]["id"]


def test_visible_endpoints_survive_occluded_elbows_and_knees():
    track, feed = BodyRecovery(), Feed()
    pose = visible_person(hide=(13, 14, 25, 26, 16))
    for stamp in (0, 50, 100):
        packet = step(track, feed, pose, stamp)
    joints = packet["bodies"][0]["joints"]
    assert [joints[j]["status"] for j in (3, 6, 11, 14)] == [0, 0, 0, 0]
    assert [joints[j]["status"] for j in (16, 12, 15)] == [1, 1, 1]
    assert joints[17]["status"] == 0 and joints[7]["status"] == 0


def test_one_native_detection_does_not_interrupt_an_active_rgb_track():
    track, feed, pose = BodyRecovery(), Feed(), visible_person()
    for stamp in (0, 50, 100):
        recovered = step(track, feed, pose, stamp)
    optical = recovered["bodies"][0]
    native = {**optical, "id": 7, "joints": [{**j, "status": 2} for j in optical["joints"]]}
    feed.body_id = 7
    feed.native = [native]
    for _ in range(3):
        assert step(track, feed, pose, 150)["bodies"][0]["id"] == optical["id"]
    feed.native = []
    assert step(track, feed, pose, 190)["bodies"][0]["id"] == optical["id"]
    feed.native = [native]
    for stamp in (230, 265):
        assert step(track, feed, pose, stamp) is not None
    assert step(track, feed, pose, 300) is None and track.preview(300) is None


def test_occluded_elbow_does_not_admit_unreachable_wrist():
    track, feed = BodyRecovery(), Feed()
    pose = visible_person(hide=(13,))
    # The wrist is in frame but on the opposite side, beyond this arm's reach.
    uv = list(pose.landmarks_uv)
    uv[15] = (0.99, uv[15][1])
    pose = replace(pose, landmarks_uv=tuple(uv))
    for stamp in (0, 50, 100):
        packet = step(track, feed, pose, stamp)
    joints = packet["bodies"][0]["joints"]
    assert joints[16]["status"] == 0 and joints[4]["status"] == 0
    assert joints[17]["status"] == 1


def test_rejects_ambiguous_or_partial_body_and_restaged_session():
    track, feed = BodyRecovery(), Feed()
    for pose in (None, visible_person(count=2), visible_person(hide=(11, 12, 23, 24))):
        for stamp in (20, 80, 145):
            assert step(track, feed, pose, stamp) is None
    pose = visible_person()
    for stamp in (200, 260, 325):
        confirmed = step(track, feed, pose, stamp)
    assert confirmed is not None
    feed.session = "reopened"
    assert step(track, feed, pose, 370) is None


def test_second_person_cannot_start_or_steal_an_established_recovery():
    track, feed, pose = BodyRecovery(), Feed(), visible_person()
    multi = replace(pose, person_count=2, continues_recovered_body=True)
    assert step(track, feed, multi, 0) is None
    for stamp in (15, 65, 115):
        initial = step(track, feed, pose, stamp)
    reference = track.reference_torso(160)
    body_id = initial["bodies"][0]["id"]

    # One subject moves left while a separate bystander appears on the right.
    def landmarks(shift, mirror):
        return [
            SimpleNamespace(x=(1 - u if mirror else u) + shift, y=v, visibility=1.0, presence=1.0)
            for u, v in pose.landmarks_uv
        ]

    match = BodyOrientationTracker._isolated_torso
    for mirrored in (False, True):
        player = landmarks(0.02, mirrored)
        bystander = landmarks(0.35, mirrored)
        assert match([player, bystander], reference, mirrored) == 0
        assert match([bystander, player], reference, mirrored) == 1
        # Entering the player's torso region, then crossing directly in front.
        for offset in (0.13, 0.035, 0.0, -0.06):
            assert match([player, landmarks(offset, mirrored)], reference, mirrored) is None
        assert match([bystander, landmarks(-0.32, mirrored)], reference, mirrored) is None

    observed = step(track, feed, multi, 160)["bodies"][0]
    assert observed["id"] == body_id and not observed["rootDepthMeasured"]
    assert step(track, feed, replace(multi, continues_recovered_body=False), 200) is None
    assert track.reference_torso(220) is None and step(track, feed, multi, 220) is None
    for stamp in (300, 350, 400):
        step(track, feed, pose, stamp)
    assert track.reference_torso(580) is None and step(track, feed, multi, 580) is None
    feed.session = "new camera session"
    assert step(track, feed, multi, 630) is None


def test_metric_body_needs_separate_foreground_depth():
    pose = visible_person()
    for foreground in (False, True):
        track, feed = BodyRecovery(), Feed()
        for stamp in (20, 80, 145):
            packet = step(track, feed, pose, stamp, depth_surface(foreground))
        body = packet["bodies"][0]
        assert body["rootDepthMeasured"] == foreground
        assert body["joints"][9]["status"] == (2 if foreground else 1)
        assert abs(body["joints"][9]["position"]["z"] - 2000) < 20


def test_foot_only_depth_is_fresh_per_exposure_and_does_not_grant_root_travel():
    track, feed, pose = BodyRecovery(), Feed(), visible_person()
    for stamp in (0, 60, 120):
        raw = step(track, feed, pose, stamp)
    joints = raw["bodies"][0]["joints"]
    knee, ankle = (np.array([joints[i]["position"][k] for k in "xyz"]) for i in (11, 12))
    ray = ankle / np.linalg.norm(ankle)
    near = 2 * (knee @ ray) * ray - ankle
    assert ankle[2] - near[2] > 165
    grid = np.full((120, 160), 4300, np.uint16)
    for p in np.linspace(knee, near, 32):
        x, y = ((p[:2] / p[2] * [545, -545] + [319.5, 239.5]) / 4).astype(int)
        grid[y - 2 : y + 3, x - 2 : x + 3] = round(p[2])
    yy, xx = np.mgrid[2:480:4, 2:640:4]
    frame = SimpleNamespace(
        stamp_ms=180,
        _project_surface=lambda: (np.column_stack((xx.ravel(), yy.ravel())), grid.ravel(), None),
    )
    for stamp, exposure, expected in ((180, 180, 2), (210, 180, 1), (275, 220, 1)):
        frame.stamp_ms = exposure
        actor = step(track, feed, pose, stamp, frame)["bodies"][0]
        assert not actor["rootDepthMeasured"]
        assert actor["joints"][9]["status"] == 1
        assert actor["joints"][12]["status"] == expected
        assert abs(actor["joints"][12]["position"]["z"] - near[2]) < 22
