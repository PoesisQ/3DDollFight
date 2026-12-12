import sys
from pathlib import Path
from types import SimpleNamespace

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from leg_depth import LegDepthTrack, registered_depth, surface_joint  # noqa: E402


def pixels(points):
    return points[..., :2] / points[..., 2, None] * [545, -545] + [319.5, 239.5]


def geometry():
    points = np.array([[0, 0, 2100], [100, -255, 1900], [230, -340, 1580]], dtype=float)
    uv = pixels(points)
    model = points.copy()
    ray = points[2] / np.linalg.norm(points[2])
    model[2] = 2 * (points[1] @ ray) * ray - points[2]
    np.testing.assert_allclose(uv, pixels(model))
    return points, model, uv


def shin_grid(points):
    grid = np.full((120, 160), 4900, np.uint16)
    for p in np.linspace(points[1], points[2], 32):
        x, y = (pixels(p) / 4).astype(int)
        grid[y - 2 : y + 3, x - 2 : x + 3] = round(p[2])
    return grid


def test_local_shin_range_resolves_the_wrong_branch_even_without_a_torso_range():
    truth, model, uv = geometry()
    assert model[2, 2] - truth[2, 2] > 500
    leg = LegDepthTrack()
    for stamp, grid in ((0, shin_grid(truth)), (70, None), (140, None)):
        out = model.copy()
        status = np.ones(3, dtype=int)
        leg.fit(out, uv, status, grid, None, stamp)
        assert list(status) == [1, 1, 2 if grid is not None else 1]
        np.testing.assert_allclose(out[2], truth[2], atol=16)
    # A missing ankle ends that hypothesis. The next player starts from their own observation.
    leg.fit(model.copy(), uv, np.array([1, 1, 0]), None, None, 170)
    out = model.copy()
    leg.fit(out, uv, np.ones(3), None, None, 200)
    np.testing.assert_allclose(out, model)


def test_per_exposure_motion_preserves_retraction_and_a_steady_repeated_pose():
    truth, model, uv = geometry()
    leg = LegDepthTrack()
    for n in range(8):
        out = truth.copy()
        leg.fit(out, uv, np.ones(3), None, None, 40 * n)
        np.testing.assert_allclose(out, truth)
    out = model.copy()
    leg.fit(out, uv, np.ones(3), None, None, 320)
    np.testing.assert_allclose(out, truth, atol=1)
    # A later, visibly different leg with a current measured surface takes effect immediately.
    next_leg = truth.copy()
    next_leg[2] = next_leg[1] + [-160, -250, 210]
    out = next_leg.copy()
    leg.fit(out, pixels(next_leg), np.ones(3), shin_grid(next_leg), None, 360)
    np.testing.assert_allclose(out[2], next_leg[2], atol=20)


def test_flat_wall_sparse_pixels_and_foreign_occluder_do_not_measure_an_ankle():
    grid = np.full((120, 160), 2000, np.uint16)
    parent, end = np.array([[0, 0, 2000], [270, -220, 2000]])
    uv, target = pixels(np.array([parent, end]))
    length = np.linalg.norm(end - parent)
    assert surface_joint(grid, uv, target, parent, length, None) is None
    grid.fill(65535)
    x, y = (target / 4).astype(int)
    grid[y, x] = 2000
    assert surface_joint(grid, uv, target, parent, length, None) is None
    frame = SimpleNamespace(
        _project_surface=lambda: (
            np.array([[202, 202], [202, 202], [206, 202]]),
            np.array([1780, 1900, 1900], np.uint16),
            np.array([8, 7, 7]),
        )
    )
    grid, owned = registered_depth(frame, 7)
    assert grid[50, 50] == 65535 and not owned[50, 50]
    assert grid[50, 51] == 1900 and owned[50, 51]


def test_end_on_shoe_requires_visible_same_player_surface_in_front_of_parent():
    parent = np.array([0, 0, 2000])
    uv = pixels(parent)
    grid = np.full((120, 160), 1620, np.uint16)
    owner = np.ones_like(grid, dtype=bool)
    assert surface_joint(grid, uv, uv, parent, 380, None) is None
    np.testing.assert_allclose(surface_joint(grid, uv, uv, parent, 380, None, owner), [0, 0, 1620])
    grid.fill(2380)
    assert surface_joint(grid, uv, uv, parent, 380, None, owner) is None


def test_visible_knee_keeps_its_own_range_when_the_ankle_leaves_the_image():
    truth, _, uv = geometry()
    grid = shin_grid(np.array([truth[0], truth[0], truth[1]]))
    ray = truth[1] / np.linalg.norm(truth[1])
    wrong = truth.copy()
    wrong[1] = 2 * (truth[0] @ ray) * ray - truth[1]
    uv[2] = np.nan
    status = np.array([1, 1, 0])
    LegDepthTrack().fit(wrong, uv, status, grid, None, 80)
    assert list(status) == [1, 2, 0]
    np.testing.assert_allclose(wrong[1], truth[1], atol=12)


def test_unbound_person_mask_needs_agreement_across_the_torso():
    yy, xx = np.mgrid[2:480:4, 2:640:4]
    uv = np.column_stack((xx.ravel(), yy.ravel()))
    ids = np.zeros_like(xx, dtype=np.uint8)
    anchors = np.array([[260, 180], [380, 180], [280, 300], [360, 300]])
    for x, y in anchors:
        ids[y // 4 - 3 : y // 4 + 4, x // 4 - 3 : x // 4 + 4] = 7
    frame = SimpleNamespace(
        _project_surface=lambda: (uv, np.full(uv.shape[0], 2200, np.uint16), ids.ravel())
    )
    grid, owner = registered_depth(frame, 0, anchors, 2210)
    assert owner[45, 65] and grid[45, 65] == 2200
    ids[72:80, 87:94] = 8
    grid, owner = registered_depth(frame, 0, anchors, 2210)
    assert owner is None and grid[45, 65] == 65535
