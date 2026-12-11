"""Train Context-Gated Equivariant DCT-Manifold-siMLPe on CMU and benchmark Astra recordings."""

import argparse
import csv
import gzip
import hashlib
import json
import os
import subprocess
import tempfile
import time
import zipfile
from pathlib import Path

os.environ.setdefault("OPENBLAS_NUM_THREADS", "1")
import numpy as np

ROOT = Path(__file__).resolve().parents[2]
ROOT_JOINT = 9
FRAMES = 8
JOINTS = 19
DCT_MODES = 4
MOT_DIM = 14
CTX_DIM = 16
HIDDEN = 32
OUT_HORIZONS = 2
HORIZONS = np.array([2, 3])
LIMBS = ((16, 4), (17, 7), (11, 12), (14, 15))
FULL_ARMS = ((3, 16, 4), (6, 17, 7))
CMU_INDEX = (4, 2, 5, 6, 7, 8, 9, 10, 1, 0, 11, 12, 13, 15, 16, 17, 7, 10, 3)

PARENT = (18, 8, 1, 2, 16, 1, 5, 17, 9, -1, 9, 10, 11, 9, 13, 14, 3, 6, 1)
PARENT_SAFE = np.array([p if p >= 0 else ROOT_JOINT for p in PARENT], dtype=np.int32)
ROOT_FIRST = (9, 8, 1, 18, 0, 2, 3, 16, 4, 5, 6, 17, 7, 10, 11, 12, 13, 14, 15)
MIRROR_ARR = np.array(
    (0, 1, 5, 6, 7, 2, 3, 4, 8, 9, 13, 14, 15, 10, 11, 12, 17, 16, 18), dtype=np.int32
)
LIMB_ROOT = (-1, -1, -1, 2, 2, -1, 5, 5, -1, -1, -1, 10, 10, -1, 13, 13, 2, 5, -1)
REST_Y = np.array(
    (1, 1, 0, -1, -1, 0, -1, -1, 1, 0, 0, -1, -1, 0, -1, -1, -1, -1, 1), dtype=np.float32
)
DEFAULT_LEN = np.array(
    (
        0.10,
        0.22,
        0.19,
        0.28,
        0.07,
        0.19,
        0.28,
        0.07,
        0.16,
        0.00,
        0.14,
        0.41,
        0.40,
        0.14,
        0.41,
        0.40,
        0.25,
        0.25,
        0.11,
    ),
    dtype=np.float32,
)
GROUP_TRUNK = np.array(
    [1.0 if j in (0, 1, 8, 9, 18) else 0.0 for j in range(JOINTS)], dtype=np.float32
)
GROUP_PROX = np.array(
    [1.0 if j in (2, 5, 10, 13) else 0.0 for j in range(JOINTS)], dtype=np.float32
)
GROUP_MID = np.array([1.0 if j in (3, 6, 11, 14) else 0.0 for j in range(JOINTS)], dtype=np.float32)
GROUP_DIST = np.array(
    [1.0 if j in (4, 7, 12, 15, 16, 17) else 0.0 for j in range(JOINTS)], dtype=np.float32
)

RESIDUAL_CAP = np.float32(0.30)
LEGACY_INPUT, LEGACY_HIDDEN, LEGACY_OUTPUT = 8 * (19 * 4 + 1), 16, 2 * 19 * 3


def _build_dct_basis():
    basis = np.zeros((DCT_MODES, FRAMES), dtype=np.float32)
    for k in range(DCT_MODES):
        weight = np.sqrt(1.0 / FRAMES) if k == 0 else np.sqrt(2.0 / FRAMES)
        for t in range(FRAMES):
            basis[k, t] = np.float32(weight * np.cos(np.pi * (2 * t + 1) * k / (2.0 * FRAMES)))
    return basis


def _build_ancestor_matrix():
    mat = np.zeros((JOINTS, JOINTS), dtype=np.float32)
    for j in range(JOINTS):
        cur = j
        while cur != ROOT_JOINT and cur >= 0:
            mat[j, cur] = 1.0
            cur = PARENT[cur]
    return mat


DCT_BASIS = _build_dct_basis()
ANCESTOR_MAT = _build_ancestor_matrix()


def _norm3(vec):
    v = np.asarray(vec, dtype=np.float64)
    return np.sqrt(np.sum(v * v, axis=-1)).astype(np.float32)


def _to_body(vec, ux, uz):
    v = np.asarray(vec, dtype=np.float32)
    vx = v[..., 0].astype(np.float64)
    vz = v[..., 2].astype(np.float64)
    ux64, uz64 = np.float64(ux), np.float64(uz)
    out = np.empty_like(v, dtype=np.float32)
    out[..., 0] = (vx * ux64 + vz * uz64).astype(np.float32)
    out[..., 1] = v[..., 1]
    out[..., 2] = (-vx * uz64 + vz * ux64).astype(np.float32)
    return out


def _from_body(vec, ux, uz):
    v = np.asarray(vec, dtype=np.float32)
    vx = v[..., 0].astype(np.float64)
    vz = v[..., 2].astype(np.float64)
    ux64, uz64 = np.float64(ux), np.float64(uz)
    out = np.empty_like(v, dtype=np.float32)
    out[..., 0] = (vx * ux64 - vz * uz64).astype(np.float32)
    out[..., 1] = v[..., 1]
    out[..., 2] = (vx * uz64 + vz * ux64).astype(np.float32)
    return out


def legacy_features(points, stamps):
    """Original pelvis-relative hold features used by the 11.8K-param Euclidean MLP baseline."""
    relative = points - points[:, ROOT_JOINT : ROOT_JOINT + 1]
    visible = np.isfinite(relative).all(axis=2)
    last = np.zeros((19, 3), dtype=np.float32)
    carried = np.empty_like(relative, dtype=np.float32)
    for i in range(8):
        last[visible[i]] = relative[i, visible[i]]
        carried[i] = last
    carried[:-1] -= last
    age = (stamps - stamps[-1])[:, None]
    inputs = np.column_stack((carried.reshape(8, 57), visible, age))
    return inputs.ravel().astype(np.float32), last


def manifold_features(points, stamps):
    """Extract equivariant motion & context tensors matching PoseResidualMlp.cs in float32."""
    pts = np.asarray(points, dtype=np.float64)
    finite_joint = np.isfinite(pts).all(axis=2)
    root_ok = finite_joint[:, ROOT_JOINT]
    vis = root_ok[:, None] & finite_joint

    pts_mm = np.where(np.isfinite(pts), pts * 1000.0, 0.0).astype(np.float32)
    root_mm = np.where(root_ok[:, None], pts_mm[:, ROOT_JOINT], np.float32(0.0))
    rel = np.where(
        vis[:, :, None], (pts_mm - root_mm[:, None, :]) * np.float32(0.001), np.float32(0.0)
    ).astype(np.float32)

    if root_ok.any():
        z_vals = (pts_mm[root_ok, ROOT_JOINT, 2] * np.float32(0.001)).astype(np.float64)
        z_root = float(np.clip(np.mean(z_vals), 1.2, 4.5))
    else:
        z_root = 2.2
    depth_factor = np.float32(np.clip((z_root / 2.2) ** 2 - 1.0, -0.6, 2.5))

    seen_any = vis.any(axis=0)
    first_seen = np.where(seen_any, np.argmax(vis, axis=0), -1).astype(np.int32)
    last_seen = np.where(seen_any, (FRAMES - 1) - np.argmax(vis[::-1], axis=0), -1).astype(np.int32)

    raw_bone_len = np.zeros(JOINTS, dtype=np.float32)
    for j in range(JOINTS):
        if j == ROOT_JOINT:
            continue
        p = PARENT[j]
        both = vis[:, j] & vis[:, p]
        if not both.any():
            continue
        d = _norm3(rel[both, j] - rel[both, p])
        good = (d > np.float32(0.015)) & (d < np.float32(0.95))
        if good.any():
            raw_bone_len[j] = np.float32(np.sum(d[good].astype(np.float64)) / int(good.sum()))
    bone_len = np.where(
        raw_bone_len > np.float32(0.0), raw_bone_len, raw_bone_len[MIRROR_ARR]
    ).astype(np.float32)

    carried = np.zeros((FRAMES, JOINTS, 3), dtype=np.float32)
    any_root = bool(first_seen[ROOT_JOINT] >= 0)
    for j in ROOT_FIRST:
        if j == ROOT_JOINT or first_seen[j] < 0:
            continue
        p = PARENT[j]
        parent_seen = bool(first_seen[p] >= 0)
        length = bone_len[j]
        t_first = int(first_seen[j])
        carried[t_first, j] = rel[t_first, j]
        for t in range(t_first + 1, FRAMES):
            if vis[t, j]:
                carried[t, j] = rel[t, j]
                continue
            cur = (
                carried[t - 1, j] + (carried[t, p] - carried[t - 1, p])
                if parent_seen
                else carried[t - 1, j].copy()
            )
            if parent_seen and length > np.float32(0.015):
                bone = cur - carried[t, p]
                norm = _norm3(bone)
                if norm > np.float32(1e-6):
                    cur = carried[t, p] + bone * np.float32(length / norm)
            carried[t, j] = cur
        for t in range(t_first - 1, -1, -1):
            cur = (
                carried[t + 1, j] + (carried[t, p] - carried[t + 1, p])
                if parent_seen
                else carried[t + 1, j].copy()
            )
            if parent_seen and length > np.float32(0.015):
                bone = cur - carried[t, p]
                norm = _norm3(bone)
                if norm > np.float32(1e-6):
                    cur = carried[t, p] + bone * np.float32(length / norm)
            carried[t, j] = cur

    lat_x, lat_z = 0.0, 0.0
    if first_seen[2] >= 0 and first_seen[5] >= 0:
        lat_x += float(
            np.sum(carried[:, 2, 0].astype(np.float64) - carried[:, 5, 0].astype(np.float64))
        )
        lat_z += float(
            np.sum(carried[:, 2, 2].astype(np.float64) - carried[:, 5, 2].astype(np.float64))
        )
    if first_seen[10] >= 0 and first_seen[13] >= 0:
        lat_x += float(
            np.sum(carried[:, 10, 0].astype(np.float64) - carried[:, 13, 0].astype(np.float64))
        )
        lat_z += float(
            np.sum(carried[:, 10, 2].astype(np.float64) - carried[:, 13, 2].astype(np.float64))
        )
    lat_norm = float(np.sqrt(lat_x * lat_x + lat_z * lat_z))
    ux = np.float32(lat_x / lat_norm) if lat_norm > 1e-4 else np.float32(1.0)
    uz = np.float32(lat_z / lat_norm) if lat_norm > 1e-4 else np.float32(0.0)

    body_carried = np.zeros_like(carried)
    seen_mask = first_seen >= 0
    if seen_mask.any():
        body_carried[:, seen_mask] = _to_body(carried[:, seen_mask], ux, uz)

    for j in ROOT_FIRST[1:]:
        if first_seen[j] >= 0 or not any_root:
            continue
        p = PARENT[j]
        m = int(MIRROR_ARR[j])
        mp = PARENT[m]
        length = bone_len[j] if bone_len[j] > np.float32(0.015) else DEFAULT_LEN[j]
        grav = np.array([0.0, np.float32(REST_Y[j] * length), 0.0], dtype=np.float32)
        can_mirror = m != j and first_seen[m] >= 0 and mp >= 0 and first_seen[mp] >= 0
        for t in range(FRAMES):
            if can_mirror:
                bm = body_carried[t, m] - body_carried[t, mp]
                refl = np.array([-bm[0], bm[1], bm[2]], dtype=np.float32)
                blend = (
                    np.float32(0.65) * refl + np.float32(0.35) * grav
                    if REST_Y[j] != np.float32(0.0)
                    else refl
                )
                n = _norm3(blend)
                offset = blend * np.float32(length / n) if n > np.float32(1e-6) else grav
                body_carried[t, j] = body_carried[t, p] + offset
            else:
                body_carried[t, j] = body_carried[t, p] + grav

    anchor = body_carried[-1].copy()
    tree_anchor_cam = _from_body(anchor, ux, uz)

    local_bone = np.zeros_like(body_carried)
    non_root = np.arange(JOINTS) != ROOT_JOINT
    local_bone[:, non_root] = body_carried[:, non_root] - body_carried[:, PARENT_SAFE[non_root]]

    dp = (body_carried - anchor[None, :, :]).astype(np.float64)
    dl = (local_bone - local_bone[-1:, :, :]).astype(np.float64)
    dct_pelvis = np.einsum("kt,tjc->kjc", DCT_BASIS.astype(np.float64), dp).astype(np.float32)
    dct_local = np.einsum("kt,tjc->kjc", DCT_BASIS.astype(np.float64), dl).astype(np.float32)

    mot = np.zeros((JOINTS, 3, MOT_DIM), dtype=np.float32)
    for j in range(JOINTS):
        ps = PARENT_SAFE[j]
        mot[j, :, 0:4] = dct_pelvis[:, j, :].T * np.float32(10.0)
        mot[j, :, 4:8] = dct_local[:, j, :].T * np.float32(10.0)
        mot[j, :, 8:12] = dct_pelvis[:, ps, :].T * np.float32(10.0)
        mot[j, :, 12] = (body_carried[6, j, :] - anchor[j, :]) * np.float32(15.0)
        mot[j, :, 13] = (body_carried[5, j, :] - anchor[j, :]) * np.float32(10.0)

    stamps64 = np.asarray(stamps, dtype=np.float64)
    t_end = np.float32(stamps64[-1])
    cadence = np.float32(
        np.clip(((float(stamps64[-1]) - float(stamps64[0])) / (7.0 / 30.0)) - 1.0, -0.5, 1.5)
    )
    cam_axis = np.array([abs(float(uz)), 0.0, abs(float(ux))], dtype=np.float32)

    ctx = np.zeros((JOINTS, 3, CTX_DIM), dtype=np.float32)
    obs_gate = np.zeros(JOINTS, dtype=np.float32)
    for j in range(JOINTS):
        p = PARENT[j]
        cf = np.float32(0.0)
        if j != ROOT_JOINT and p != ROOT_JOINT:
            b1, b0 = local_bone[-1, j], local_bone[-1, p]
            n1, n0 = _norm3(b1), _norm3(b0)
            if n1 > np.float32(1e-4) and n0 > np.float32(1e-4):
                dot = (
                    float(b1[0]) * float(b0[0])
                    + float(b1[1]) * float(b0[1])
                    + float(b1[2]) * float(b0[2])
                )
                cf = np.clip(
                    np.float32(dot / (float(n1) * float(n0))),
                    np.float32(-1.0),
                    np.float32(1.0),
                )

        lr = LIMB_ROOT[j]
        ext_ratio = np.float32(0.0)
        rad_out = np.float32(0.0)
        if lr >= 0:
            if lr == 2:
                clen = (
                    float(bone_len[3])
                    + float(bone_len[16])
                    + (float(bone_len[4]) if j == 4 else 0.0)
                )
            elif lr == 5:
                clen = (
                    float(bone_len[6])
                    + float(bone_len[17])
                    + (float(bone_len[7]) if j == 7 else 0.0)
                )
            elif lr == 10:
                clen = float(bone_len[11]) + float(bone_len[12])
            else:
                clen = float(bone_len[14]) + float(bone_len[15])
            span = anchor[j] - anchor[lr]
            dist = float(_norm3(span))
            if clen > 0.10 and dist > 1e-4:
                ext_ratio = np.float32(np.clip(dist / clen, 0.0, 1.2))
                v_tr = -dct_pelvis[1, j]
                rad_dot = (
                    float(v_tr[0]) * float(span[0])
                    + float(v_tr[1]) * float(span[1])
                    + float(v_tr[2]) * float(span[2])
                ) / dist
                rad_out = np.float32(np.clip(rad_dot * 12.0, -2.0, 2.0))

        if last_seen[j] >= 0:
            miss = np.clip(
                np.float32(t_end - np.float32(stamps64[last_seen[j]])),
                np.float32(0.0),
                np.float32(0.5),
            )
            if j != ROOT_JOINT:
                obs_gate[j] = np.clip(
                    np.float32(np.float32(1.0) - (miss - np.float32(0.10)) / np.float32(0.22)),
                    np.float32(0.0),
                    np.float32(1.0),
                )
        else:
            miss = np.float32(0.5)

        lf = np.float32(np.clip(float(_norm3(dct_pelvis[1, j])) * 12.0, 0.0, 3.0))
        accel = body_carried[7, j] - np.float32(2.0) * body_carried[6, j] + body_carried[5, j]
        hf = np.float32(np.clip(float(_norm3(accel)) * 15.0, 0.0, 3.0))

        for c in range(3):
            ctx[j, c] = np.array(
                [
                    np.float32(1.0),
                    np.float32(1.0 if vis[7, j] else 0.0),
                    np.float32(1.0 if vis[6, j] else 0.0),
                    miss * np.float32(4.0),
                    cf,
                    ext_ratio,
                    rad_out,
                    lf,
                    hf,
                    depth_factor,
                    cam_axis[c],
                    cadence,
                    GROUP_TRUNK[j],
                    GROUP_PROX[j],
                    GROUP_MID[j],
                    GROUP_DIST[j],
                ],
                dtype=np.float32,
            )

    meta = {
        "anchor": anchor,
        "tree_anchor_cam": tree_anchor_cam,
        "bone_len": bone_len,
        "ever_seen": first_seen >= 0,
        "vis_last": vis[-1].copy(),
        "obs_gate": obs_gate,
        "ux": ux,
        "uz": uz,
    }
    return mot, ctx, meta


def equivariant_raw_forward(mot, ctx, weights):
    """Bit-exact float64-accumulated, float32-rounded forward pass matching PoseResidualMlp.cs."""
    w_mot, w_ctx, b_ctx, v_out = weights
    sum_m = (mot.astype(np.float64) @ w_mot.astype(np.float64)).astype(np.float32)
    hm = np.tanh(sum_m.astype(np.float64)).astype(np.float32)

    sum_c = (ctx.astype(np.float64) @ w_ctx.astype(np.float64) + b_ctx.astype(np.float64)).astype(
        np.float32
    )
    pre_c = np.float32(0.5) * sum_c
    gc = np.float32(1.0) + np.tanh(pre_c.astype(np.float64)).astype(np.float32)
    z = (hm * gc).astype(np.float32)

    raw_last = (z.astype(np.float64) @ v_out.astype(np.float64)).astype(np.float32)
    if mot.ndim == 3:
        return np.transpose(raw_last, (2, 0, 1))
    return np.transpose(raw_last, (0, 3, 1, 2))


def manifold_predict_single(points, stamps, weights):
    """Single-window prediction in camera pelvis-relative metres matching PoseResidualMlp.cs."""
    mot, ctx, meta = manifold_features(points, stamps)
    raw = equivariant_raw_forward(mot, ctx, weights)
    anchor = meta["anchor"]
    bone_len = meta["bone_len"]
    ever_seen = meta["ever_seen"]
    vis_last = meta["vis_last"]
    obs_gate = meta["obs_gate"]
    ux, uz = meta["ux"], meta["uz"]

    pred_cam = np.zeros((OUT_HORIZONS, JOINTS, 3), dtype=np.float32)
    for hz in range(OUT_HORIZONS):
        pred_body = np.zeros((JOINTS, 3), dtype=np.float32)
        for j in ROOT_FIRST[1:]:
            p = PARENT[j]
            b_anc = anchor[j] - anchor[p]
            g = obs_gate[j]
            if g > np.float32(0.0):
                u = np.tanh((raw[hz, j] / RESIDUAL_CAP).astype(np.float64)).astype(np.float32)
                res = RESIDUAL_CAP * u * g
            else:
                res = np.zeros(3, dtype=np.float32)
            b_new = b_anc + res
            length = bone_len[j]
            if length > np.float32(0.015) and ever_seen[j] and ever_seen[p]:
                norm = _norm3(b_new)
                if norm > np.float32(1e-6):
                    target_len = (
                        length
                        if not vis_last[j]
                        else np.clip(norm, np.float32(0.95) * length, np.float32(1.05) * length)
                    )
                    b_new = b_new * np.float32(target_len / norm)
            pred_body[j] = pred_body[p] + b_new
        pred_cam[hz] = _from_body(pred_body, ux, uz)
    return pred_cam


def manifold_predict_batch(mot_batch, ctx_batch, metas, weights):
    """Vectorized batch inference matching manifold_predict_single across N windows."""
    raw = equivariant_raw_forward(mot_batch, ctx_batch, weights)
    n = len(mot_batch)
    anchor = metas["anchor"]
    bone_len = metas["bone_len"]
    ever_seen = metas["ever_seen"]
    vis_last = metas["vis_last"]
    obs_gate = metas["obs_gate"]
    ux, uz = metas["ux"], metas["uz"]

    b_anc = anchor - anchor[:, PARENT_SAFE]
    b_anc[:, ROOT_JOINT] = np.float32(0.0)

    g = obs_gate[:, None, :, None]
    u = np.tanh((raw / RESIDUAL_CAP).astype(np.float64)).astype(np.float32)
    res = np.where(g > np.float32(0.0), RESIDUAL_CAP * u * g, np.float32(0.0)).astype(np.float32)
    res[:, :, ROOT_JOINT] = np.float32(0.0)

    b_new = (b_anc[:, None] + res).astype(np.float32)
    proj_mask = (bone_len > np.float32(0.015)) & ever_seen & ever_seen[:, PARENT_SAFE]
    proj_mask[:, ROOT_JOINT] = False

    norms = _norm3(b_new)
    valid_proj = proj_mask[:, None, :] & (norms > np.float32(1e-6))
    len_b = bone_len[:, None, :]
    lo = np.float32(0.95) * len_b
    hi = np.float32(1.05) * len_b
    clamped_len = np.clip(norms, lo, hi).astype(np.float32)
    target_len = np.where(~vis_last[:, None, :], len_b, clamped_len).astype(np.float32)
    scale = np.where(
        valid_proj,
        (target_len / np.maximum(norms, np.float32(1e-6))).astype(np.float32),
        np.float32(1.0),
    )
    b_tilde = b_new * scale[..., None]
    b_tilde[:, :, ROOT_JOINT] = np.float32(0.0)

    pred_body = np.zeros((n, OUT_HORIZONS, JOINTS, 3), dtype=np.float32)
    for j in ROOT_FIRST[1:]:
        p = PARENT[j]
        pred_body[:, :, j] = pred_body[:, :, p] + b_tilde[:, :, j]

    vx = pred_body[..., 0].astype(np.float64)
    vz = pred_body[..., 2].astype(np.float64)
    ux64 = ux[:, None, None].astype(np.float64)
    uz64 = uz[:, None, None].astype(np.float64)
    pred_cam = np.empty_like(pred_body)
    pred_cam[..., 0] = (vx * ux64 - vz * uz64).astype(np.float32)
    pred_cam[..., 1] = pred_body[..., 1]
    pred_cam[..., 2] = (vx * uz64 + vz * ux64).astype(np.float32)
    return pred_cam


def sdk_order(points):
    """Map canonical19 to SDK coordinates. The two hand centres are synthetic."""
    p = np.asarray(points, dtype=np.float32)[:, CMU_INDEX] * [-1, 1, -1]
    for hand, wrist, elbow in ((4, 16, 3), (7, 17, 6)):
        arm = p[:, wrist] - p[:, elbow]
        p[:, hand] += 0.07 * arm / np.maximum(1e-6, np.linalg.norm(arm, axis=1, keepdims=True))
    return p


def _rotate_yaw(points, theta):
    c, s = np.float32(np.cos(theta)), np.float32(np.sin(theta))
    out = points.copy()
    x, z = points[..., 0], points[..., 2]
    out[..., 0] = c * x - s * z
    out[..., 2] = s * x + c * z
    return out


def _stack_metas(meta_list):
    keys = (
        "anchor",
        "tree_anchor_cam",
        "bone_len",
        "ever_seen",
        "vis_last",
        "obs_gate",
        "ux",
        "uz",
    )
    return {k: np.asarray([m[k] for m in meta_list]) for k in keys}


def cmu_windows():
    """Build zero-leakage CMU train/validation splits with structured-light RGB-D noise."""
    manifold_splits = {key: ([], [], [], [], []) for key in ("train", "validation")}
    legacy_splits = {key: ([], []) for key in ("train", "validation")}
    clips = {key: [] for key in manifold_splits}
    rng = np.random.default_rng(313)
    rng_legacy = np.random.default_rng(313)

    for path in sorted((ROOT / "data/samples").glob("cmu_*.json")):
        clip = json.loads(path.read_text(encoding="utf-8-sig"))
        subject = next(Path(k).stem for k in clip["source_hashes"] if k.endswith(".asf"))
        split = "validation" if subject in ("76", "88") else "train"
        clips[split].append(path.stem)
        fps = clip["fps"]
        p = sdk_order(clip["points"])

        # 1. Original clean CMU windows for the Legacy Euclidean MLP ablation baseline.
        for anchor in range(14, len(p) - 3, 2):
            stride = int(rng_legacy.integers(1, 3))
            indices = anchor + stride * np.arange(-7, 1)
            hist_clean = p[indices].copy()
            limb = LIMBS[rng_legacy.integers(4)]
            hist_clean[-rng_legacy.integers(1, 3) :, limb, :] = np.nan
            drop = rng_legacy.random((8, 19)) < 0.04
            drop[:, ROOT_JOINT] = False
            hist_clean[drop] = np.nan
            lx, llast = legacy_features(hist_clean, indices / fps)
            ltarget = p[anchor + HORIZONS] - p[anchor + HORIZONS, ROOT_JOINT, None, :]
            legacy_splits[split][0].append(lx)
            legacy_splits[split][1].append((ltarget - llast).ravel())

        # 2. SO(2)-rotated + Astra structured-light RGB-D noise windows (moving + idle stance).
        copies = 3 if split == "train" else 2
        for anchor in range(14, len(p) - 3, 2):
            for copy_idx in range(copies):
                stride = 1 if rng.random() < 0.85 else 2
                indices = anchor + stride * np.arange(-7, 1)
                yaw = float(rng.uniform(-np.pi, np.pi))
                is_static_stance = copy_idx == copies - 1 and rng.random() < 0.45
                if is_static_stance:
                    static_pose = _rotate_yaw(p[anchor : anchor + 1], yaw)
                    seq = np.repeat(static_pose, FRAMES + len(HORIZONS), axis=0)
                else:
                    seq = _rotate_yaw(p[np.concatenate([indices, anchor + HORIZONS])], yaw)

                history = seq[:FRAMES].copy()
                target_cam = seq[FRAMES:] - seq[FRAMES:, ROOT_JOINT : ROOT_JOINT + 1]

                if copy_idx == 0 and rng.random() < 0.22:
                    sigma0 = float(rng.uniform(0.0015, 0.004))
                else:
                    sigma0 = float(rng.uniform(0.0035, 0.012))
                z_cam = float(rng.uniform(1.85, 3.80))
                ratio = z_cam / 2.2
                sig_xy = sigma0 * ratio
                sig_z = 2.35 * sigma0 * (ratio * ratio)
                history[:, :, 2] += z_cam

                white = rng.normal(0.0, 1.0, history.shape).astype(np.float32)
                corr = np.zeros_like(white)
                corr[0] = white[0]
                ar_a = np.float32(0.30)
                ar_b = np.float32(np.sqrt(1.0 - 0.09))
                for t in range(1, FRAMES):
                    corr[t] = ar_a * corr[t - 1] + ar_b * white[t]
                noise = corr * np.array([sig_xy, sig_xy, sig_z], dtype=np.float32)
                speckle = rng.random((FRAMES, JOINTS)) < 0.05
                speckle[:, ROOT_JOINT] = False
                noise[:, :, 2] += np.where(
                    speckle, rng.normal(0.0, 2.2 * sig_z, (FRAMES, JOINTS)), 0.0
                ).astype(np.float32)
                history += noise

                stamps = indices / float(fps)
                jitter = rng.uniform(-0.003, 0.003, size=FRAMES)
                jitter[-1] = 0.0
                stamps = np.maximum.accumulate(stamps + jitter)

                masked_joints = np.zeros(JOINTS, dtype=bool)
                occ_draw = rng.random()
                if not is_static_stance and occ_draw < 0.70:
                    limb = LIMBS[rng.integers(4)]
                    n_occ = int(rng.integers(1, 3))
                    history[-n_occ:, limb, :] = np.nan
                    masked_joints[list(limb)] = True
                elif not is_static_stance and occ_draw < 0.84:
                    arm = FULL_ARMS[rng.integers(2)]
                    n_occ = int(rng.integers(1, 4))
                    history[-n_occ:, arm, :] = np.nan
                    masked_joints[list(arm)] = True
                elif is_static_stance and occ_draw < 0.35:
                    limb = LIMBS[rng.integers(4)]
                    history[-1:, limb, :] = np.nan
                    masked_joints[list(limb)] = True

                drop = rng.random((FRAMES, JOINTS)) < 0.04
                drop[:, ROOT_JOINT] = False
                history[drop] = np.nan

                mot, ctx, meta = manifold_features(history, stamps)
                manifold_splits[split][0].append(mot)
                manifold_splits[split][1].append(ctx)
                manifold_splits[split][2].append(meta)
                manifold_splits[split][3].append(target_cam.astype(np.float32))
                manifold_splits[split][4].append(masked_joints)

    packed_manifold = {
        s: (
            np.asarray(mots, dtype=np.float32),
            np.asarray(ctxs, dtype=np.float32),
            _stack_metas(ms),
            np.asarray(ys, dtype=np.float32),
            np.asarray(mks, dtype=bool),
        )
        for s, (mots, ctxs, ms, ys, mks) in manifold_splits.items()
    }
    packed_legacy = {
        s: tuple(np.asarray(a, dtype=np.float32) for a in pair) for s, pair in legacy_splits.items()
    }
    return packed_manifold, packed_legacy, clips


def train_legacy(splits):
    """Train the original 11,810-parameter Euclidean MLP baseline for direct ablation comparison."""
    rng = np.random.default_rng(2026)
    x, y = splits["train"]
    vx, vy = splits["validation"]
    weights = [
        rng.normal(0, 0.045, (LEGACY_INPUT, LEGACY_HIDDEN)).astype("f"),
        np.zeros(LEGACY_HIDDEN, "f"),
        rng.normal(0, 0.002, (LEGACY_HIDDEN, LEGACY_OUTPUT)).astype("f"),
        np.zeros(LEGACY_OUTPUT, "f"),
    ]
    first, second = ([np.zeros_like(w) for w in weights] for _ in range(2))
    step, best_loss, best = 0, np.inf, None
    for _epoch in range(1, 61):
        for ix in np.array_split(rng.permutation(len(x)), (len(x) + 95) // 96):
            batch = x[ix]
            hidden = np.tanh(batch @ weights[0] + weights[1])
            out = hidden @ weights[2] + weights[3]
            delta = np.clip(out - y[ix], -0.10, 0.10) / len(ix)
            dh = (delta @ weights[2].T) * (1 - hidden**2)
            grads = (batch.T @ dh, dh.sum(0), hidden.T @ delta, delta.sum(0))
            step += 1
            for w, m, v, g in zip(weights, first, second, grads, strict=True):
                m *= 0.9
                m += 0.1 * g
                v *= 0.999
                v += 0.001 * g**2
                w -= 0.001 * (m / (1 - 0.9**step)) / (np.sqrt(v / (1 - 0.999**step)) + 1e-8)
        v_out = np.tanh(vx @ weights[0] + weights[1]) @ weights[2] + weights[3]
        loss = np.linalg.norm((v_out - vy).reshape(-1, 3), axis=1).mean()
        if loss < best_loss:
            best_loss = loss
            best = [w.copy() for w in weights]
    return best


def train(splits):
    """Train Equivariant DCT-Manifold-siMLPe end-to-end through Riemannian S^2 bone projection."""
    rng = np.random.default_rng(2026)
    tr_mot, tr_ctx, tr_meta, tr_y_cam, tr_mask = splits["train"]
    va_mot, va_ctx, va_meta, va_y_cam, va_mask = splits["validation"]

    tx = tr_y_cam[..., 0].astype(np.float64)
    tz = tr_y_cam[..., 2].astype(np.float64)
    ux64 = tr_meta["ux"][:, None, None].astype(np.float64)
    uz64 = tr_meta["uz"][:, None, None].astype(np.float64)
    tr_y = np.empty_like(tr_y_cam)
    tr_y[..., 0] = (tx * ux64 + tz * uz64).astype(np.float32)
    tr_y[..., 1] = tr_y_cam[..., 1]
    tr_y[..., 2] = (-tx * uz64 + tz * ux64).astype(np.float32)

    tr_b_anc = tr_meta["anchor"] - tr_meta["anchor"][:, PARENT_SAFE]
    tr_b_anc[:, ROOT_JOINT] = 0.0
    tr_b_tgt = tr_y - tr_y[:, :, PARENT_SAFE]
    tr_b_tgt[:, :, ROOT_JOINT] = 0.0
    tr_proj = (
        (tr_meta["bone_len"] > 0.015) & tr_meta["ever_seen"] & tr_meta["ever_seen"][:, PARENT_SAFE]
    )
    tr_proj[:, ROOT_JOINT] = False
    tr_jw = np.where(tr_mask, 2.2, 1.0).astype(np.float32)
    tr_jw[:, ROOT_JOINT] = 0.0

    val_weights = np.where(va_mask, 2.0, 1.0)[:, None, :]
    val_weights[:, :, ROOT_JOINT] = 0.0

    weights = [
        rng.normal(0.0, 0.15, (MOT_DIM, HIDDEN)).astype(np.float32),
        rng.normal(0.0, 0.08, (CTX_DIM, HIDDEN)).astype(np.float32),
        np.zeros(HIDDEN, dtype=np.float32),
        np.zeros((HIDDEN, OUT_HORIZONS), dtype=np.float32),
    ]
    first = [np.zeros_like(w) for w in weights]
    second = [np.zeros_like(w) for w in weights]

    epochs = 55
    batch_size = 128
    step, best_loss, best, best_epoch = 0, np.inf, None, 0

    for epoch in range(1, epochs + 1):
        lr = 0.003 * (0.5 * (1.0 + np.cos(np.pi * (epoch - 1) / epochs)) * 0.85 + 0.15)
        perm = rng.permutation(len(tr_mot))
        for ix in np.array_split(perm, (len(tr_mot) + batch_size - 1) // batch_size):
            bsz = len(ix)
            bm = tr_mot[ix]
            bc = tr_ctx[ix]
            w_mot, w_ctx, b_ctx, v_out = weights

            hm = np.tanh(bm @ w_mot)
            th_c = np.tanh(np.float32(0.5) * (bc @ w_ctx + b_ctx))
            gc = np.float32(1.0) + th_c
            z = hm * gc
            raw = np.transpose(z @ v_out, (0, 3, 1, 2))

            gate = tr_meta["obs_gate"][ix][:, None, :, None]
            u = np.tanh(raw / RESIDUAL_CAP)
            res = RESIDUAL_CAP * u * gate
            res[:, :, ROOT_JOINT] = 0.0

            b_raw = tr_b_anc[ix][:, None] + res
            r = np.linalg.norm(b_raw, axis=-1, keepdims=True)
            r_safe = np.maximum(r, 1e-6)
            len_b = tr_meta["bone_len"][ix][:, None, :, None]
            vis_b = tr_meta["vis_last"][ix][:, None, :, None]
            p_mask = tr_proj[ix][:, None, :, None] & (r > 1e-6)
            lo, hi = 0.95 * len_b, 1.05 * len_b
            is_clamped = p_mask & (~vis_b | (r < lo) | (r > hi))
            t_len = np.where(~vis_b, len_b, np.clip(r, lo, hi))
            b_tilde = np.where(is_clamped, b_raw * (t_len / r_safe), b_raw)
            b_tilde[:, :, ROOT_JOINT] = 0.0

            pred_p = np.einsum("je,bhec->bhjc", ANCESTOR_MAT, b_tilde)
            diff_p = pred_p - tr_y[ix]
            dist_p = np.sqrt(np.sum(diff_p * diff_p, axis=-1, keepdims=True) + 1e-8)
            wj = tr_jw[ix][:, None, :, None] / (bsz * 2.0 * 18.0)
            grad_p = wj * diff_p / np.maximum(dist_p, 0.018)

            g_tilde = np.einsum("je,bhjc->bhec", ANCESTOR_MAT, grad_p)
            diff_b = b_tilde - tr_b_tgt[ix]
            dist_b = np.sqrt(np.sum(diff_b * diff_b, axis=-1, keepdims=True) + 1e-8)
            g_tilde += 0.35 * wj * diff_b / np.maximum(dist_b, 0.014)

            b_hat = b_raw / r_safe
            tangent = (t_len / r_safe) * (
                g_tilde - np.sum(g_tilde * b_hat, axis=-1, keepdims=True) * b_hat
            )
            g_raw = np.where(is_clamped, tangent, g_tilde) + 0.04 * wj * (b_raw - b_tilde)
            d_raw = g_raw * (1.0 - u * u) * gate
            d_raw[:, :, ROOT_JOINT] = 0.0
            d_out = np.transpose(d_raw, (0, 2, 3, 1))

            grad_v = np.einsum("bjch,bjco->ho", z, d_out)
            dz = d_out @ v_out.T
            d_pre_m = dz * gc * (1.0 - hm * hm)
            d_pre_c = np.float32(0.5) * dz * hm * (1.0 - th_c * th_c)
            grad_wm = np.einsum("bjcm,bjch->mh", bm, d_pre_m)
            grad_wc = np.einsum("bjck,bjch->kh", bc, d_pre_c)
            grad_bc = d_pre_c.sum(axis=(0, 1, 2))

            step += 1
            grads = (grad_wm, grad_wc, grad_bc, grad_v)
            for idx_w, (w, m, v, g) in enumerate(zip(weights, first, second, grads, strict=True)):
                g32 = g.astype(np.float32)
                m *= 0.9
                m += 0.1 * g32
                v *= 0.999
                v += 0.001 * (g32 * g32)
                m_hat = m / (1.0 - 0.9**step)
                v_hat = v / (1.0 - 0.999**step)
                if idx_w != 2:
                    w *= np.float32(1.0 - lr * 1e-3)
                w -= np.float32(lr) * m_hat / (np.sqrt(v_hat) + np.float32(1e-8))

        val_pred = manifold_predict_batch(va_mot, va_ctx, va_meta, weights)
        val_err = np.linalg.norm(val_pred - va_y_cam, axis=-1)
        loss = float((val_err * val_weights).sum() / val_weights.sum())
        if loss < best_loss:
            best_loss, best_epoch = loss, epoch
            best = [w.copy() for w in weights]
    return best, best_epoch, round(best_loss * 1000.0, 2)


def _windows_from_series(label, series):
    ts = np.array(sorted(series))
    p = np.array([series[t] for t in ts])
    for anchor in range(7, len(ts), 4):
        ix = np.arange(anchor - 7, anchor + 1)
        target_time = ts[anchor] + HORIZONS / 30
        hi = np.searchsorted(ts, target_time)
        if hi[-1] >= len(ts) or np.diff(ts[ix[0] : hi[-1] + 1]).max() > 0.105:
            continue
        if not np.isfinite(p[ix, ROOT_JOINT]).all():
            continue
        mix = ((target_time - ts[hi - 1]) / (ts[hi] - ts[hi - 1]))[:, None, None]
        truth = (1 - mix) * p[hi - 1] + mix * p[hi]
        truth -= truth[:, ROOT_JOINT : ROOT_JOINT + 1].copy()
        for limb in LIMBS:
            n = 1 + ((anchor // 4) % 2)
            if not np.isfinite(p[anchor - n : anchor + 1, limb]).all():
                continue
            history = p[ix].copy()
            history[-n:, limb, :] = np.nan
            yield label, history, ts[ix], truth, limb


def astra_windows():
    for path in sorted((ROOT / "tools/hand_tracking").glob("P[12]-joints.csv")):
        people = {}
        with path.open(encoding="utf-8-sig", newline="") as stream:
            for r in csv.DictReader(stream):
                series = people.setdefault(r["id"], {})
                stamp = float(r["t"])
                if stamp not in series:
                    series[stamp] = np.full((19, 3), np.nan)
                xyz = np.array([float(r[k]) for k in "xyz"]) / 1000
                if int(r["status"]) == 2 and np.isfinite(xyz).all() and 0.2 < xyz[2] < 8:
                    series[stamp][int(r["type"])] = xyz
        for series in people.values():
            yield from _windows_from_series(path.stem[:2], series)


def dual_capture_windows(capture_path):
    """Extract evaluation windows from a dual-camera body-frames.jsonl.gz or .zip capture."""
    people = {}

    def _consume(lines):
        for line in lines:
            if not line.strip():
                continue
            pkt = json.loads(line)
            cam = pkt.get("camera", "cam")
            frame = pkt.get("frame") or {}
            bodies = frame.get("bodies") or []
            if not bodies:
                continue
            ts_ms = frame.get("timestampMs")
            stamp = float(ts_ms) * 1e-3 if ts_ms is not None else float(pkt["host_us"]) * 1e-6
            for body in bodies:
                if body.get("status") not in (2, 3):
                    continue
                key = (cam, body.get("id"))
                series = people.setdefault(key, {})
                if stamp in series:
                    continue
                arr = np.full((19, 3), np.nan)
                for j in body.get("joints") or []:
                    jtype = int(j["type"])
                    pos = j.get("position") or {}
                    xyz = np.array([float(pos["x"]), float(pos["y"]), float(pos["z"])]) / 1000.0
                    ok = int(j.get("status", 0)) == 2 and np.isfinite(xyz).all()
                    if ok and 0.2 < xyz[2] < 8.0:
                        arr[jtype] = xyz
                series[stamp] = arr

    capture_path = Path(capture_path)
    if zipfile.is_zipfile(capture_path):
        with zipfile.ZipFile(capture_path) as zf:
            member = next(n for n in zf.namelist() if n.endswith("body-frames.jsonl.gz"))
            with gzip.open(zf.open(member), "rt", encoding="utf-8") as stream:
                _consume(stream)
    else:
        with gzip.open(capture_path, "rt", encoding="utf-8") as stream:
            _consume(stream)

    for (cam, _body_id), series in sorted(people.items()):
        yield from _windows_from_series(cam, series)


def kalman(windows, scratch):
    input_csv, output_csv = scratch / "windows.csv", scratch / "kalman.csv"
    with input_csv.open("w", newline="") as stream:
        writer = csv.writer(stream)
        for i, (_, history, ts, _, _) in enumerate(windows):
            for row, stamp in zip(history, ts, strict=True):
                fields = [i, stamp]
                for xyz in row:
                    if np.isfinite(xyz).all():
                        fields.extend((2, *(xyz * 1000)))
                    else:
                        fields.extend((0, 0, 0, 0))
                writer.writerow(fields)
    runner = Path(__file__).with_name("ScoreKalman.ps1")
    subprocess.run(
        [
            "powershell",
            "-NoProfile",
            "-ExecutionPolicy",
            "Bypass",
            "-File",
            str(runner),
            "-InputCsv",
            str(input_csv),
            "-OutputCsv",
            str(output_csv),
        ],
        check=True,
    )
    rows = np.loadtxt(output_csv, delimiter=",").reshape(len(windows), 2, 59)
    if not (
        np.all(rows[:, :, 0] == np.arange(len(windows))[:, None])
        and np.all(rows[:, :, 1] == HORIZONS)
    ):
        raise ValueError("Unexpected window order in Kalman output")
    p = rows[:, :, 2:].reshape(-1, 2, 19, 3) / 1000
    return p - p[:, :, ROOT_JOINT : ROOT_JOINT + 1]


def predictions(windows, weights, legacy_weights, filtered):
    leg_pairs = [legacy_features(w[1], w[2]) for w in windows]
    lx, llast = map(np.asarray, zip(*leg_pairs, strict=True))
    hold = np.broadcast_to(llast[:, None], filtered.shape).copy()

    leg_h = np.tanh(lx @ legacy_weights[0] + legacy_weights[1])
    leg_out = (leg_h @ legacy_weights[2] + legacy_weights[3]).reshape(filtered.shape)
    legacy_pred = hold + leg_out
    legacy_pred -= legacy_pred[:, :, ROOT_JOINT : ROOT_JOINT + 1].copy()

    man_tuples = [manifold_features(w[1], w[2]) for w in windows]
    mots = np.asarray([tup[0] for tup in man_tuples], dtype=np.float32)
    ctxs = np.asarray([tup[1] for tup in man_tuples], dtype=np.float32)
    metas = _stack_metas([tup[2] for tup in man_tuples])
    tree_hold = np.broadcast_to(metas["tree_anchor_cam"][:, None], filtered.shape).copy()
    learned = manifold_predict_batch(mots, ctxs, metas, weights)
    return {
        "hold": hold,
        "tree_hold": tree_hold,
        "kalman": filtered,
        "legacy_mlp": legacy_pred,
        "mlp": learned,
    }


def mpjpe(errors, use):
    return round(float(1000 * errors[use].mean()), 2) if use.any() else None


def score_recording_windows(windows, estimates):
    filtered = estimates["kalman"]
    target = np.array([w[3] for w in windows])
    valid = np.isfinite(target).all(-1)
    valid[:, :, ROOT_JOINT] = False
    prior = np.array([np.isfinite(w[1]).all(-1).any(0) for w in windows])
    valid &= prior[:, None]
    common = valid & np.isfinite(filtered).all(-1)
    hidden = np.zeros((len(windows), 1, 19), bool)
    fast = np.zeros_like(hidden)
    for i, (_, history, ts, _, limb) in enumerate(windows):
        hidden[i, 0, list(limb)] = True
        for joint in limb:
            seen = np.flatnonzero(np.isfinite(history[:, joint]).all(-1))
            if len(seen) < 2:
                continue
            a, b = seen[-2:]
            relative = history[:, joint] - history[:, ROOT_JOINT]
            speed = np.linalg.norm(relative[b] - relative[a]) / (ts[b] - ts[a])
            fast[i, 0, joint] = speed >= 1.35
    report = {}
    for name, mask in (
        ("body", np.ones_like(hidden)),
        ("masked_limb", hidden),
        ("fast_masked_joint", fast),
    ):
        report[name] = {}
        for j, horizon in enumerate(HORIZONS):
            use = common[:, j] & mask[:, 0]
            report[name][int(horizon)] = {
                "scored": int(use.sum()),
                "eligible": int((valid[:, j] & mask[:, 0]).sum()),
                "mpjpe_mm": {
                    method: mpjpe(np.linalg.norm(out[:, j] - target[:, j], axis=-1), use)
                    for method, out in estimates.items()
                },
            }
    return report


def named_occlusion():
    from dollfight.pipeline import load_clip, make_run

    config = {"source": "occlusion", "seed": 42, "noise_mm": 5, "dropout": 0}
    run = make_run(config)
    truth = sdk_order(load_clip("occlusion")["points"])
    raw = np.array(
        [
            [xyz if xyz is not None else [np.nan] * 3 for xyz in frame["raw"]]
            for frame in run["frames"]
        ]
    )
    observed = sdk_order(raw)
    observed[:, :, 2] += 2.5  # Place the synthetic actor in SDK camera space.
    visible = np.isfinite(observed).all(-1)
    stamps = np.arange(len(truth)) / run["fps"]
    last_seen = np.maximum.accumulate(np.where(visible, np.arange(len(truth))[:, None], -1), axis=0)
    physical = np.ones(19, dtype=bool)
    physical[[4, 7, ROOT_JOINT]] = False
    windows, masked, expired = [], [], []
    for anchor in range(7, len(truth) - max(HORIZONS)):
        missing = ~visible[anchor] & physical
        if not missing.any():
            continue
        future = anchor + HORIZONS
        target = truth[future] - truth[future, ROOT_JOINT : ROOT_JOINT + 1]
        history = slice(anchor - 7, anchor + 1)
        windows.append(
            ("occlusion", observed[history], stamps[history], target, np.where(missing)[0])
        )
        hidden = missing & ~visible[future]
        age = (future[:, None] - last_seen[anchor]) / run["fps"]
        masked.append(hidden)
        expired.append(hidden & (age > 0.18))
    masks = {
        "body_during_occlusion": np.broadcast_to(physical, (len(windows), 2, 19)),
        "masked_at_anchor_and_target": np.array(masked),
        "masked_beyond_180ms": np.array(expired),
    }
    return windows, masks, {"config": config, "fps": run["fps"], "windows": len(windows)}


def occlusion_metrics(windows, masks, estimates):
    target = np.array([w[3] for w in windows])
    truth = np.isfinite(target).all(-1)
    available = {name: np.isfinite(out).all(-1) for name, out in estimates.items()}
    prior = np.array([np.isfinite(w[1]).all(-1).any(0) for w in windows])
    available["hold"] &= prior[:, None]
    available["tree_hold"] &= prior[:, None]
    errors = {name: np.linalg.norm(out - target, axis=-1) for name, out in estimates.items()}
    common = np.logical_and.reduce([available["hold"], available["kalman"], available["mlp"]])
    report = {}
    for name, mask in masks.items():
        report[name] = {}
        for j, horizon in enumerate(HORIZONS):
            eligible = truth[:, j] & mask[:, j]
            use = eligible & common[:, j]
            methods = {}
            for method in estimates:
                own = eligible & available[method][:, j]
                methods[method] = {
                    "predicted": int(own.sum()),
                    "abstained": int(eligible.sum() - own.sum()),
                    "available_mpjpe_mm": mpjpe(errors[method][:, j], own),
                }
            report[name][int(horizon)] = {
                "eligible": int(eligible.sum()),
                "scored": int(use.sum()),
                "mpjpe_mm": {m: mpjpe(err[:, j], use) for m, err in errors.items()},
                "per_method": methods,
            }
    return report


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path, default=ROOT / "outputs/pose-prediction")
    parser.add_argument(
        "--dual-capture",
        type=Path,
        default=None,
        help="Optional dual-camera body-frames.jsonl.gz or .zip capture for zero-shot evaluation.",
    )
    args = parser.parse_args()

    splits, legacy_splits, clips = cmu_windows()
    legacy_weights = train_legacy(legacy_splits)
    weights, epoch, val_mpjpe_mm = train(splits)

    windows = list(astra_windows())
    if not windows:
        raise ValueError("No paired Astra test windows")
    synthetic, masks, synthetic_report = named_occlusion()

    extra_windows = []
    dual_path = args.dual_capture
    if dual_path is None and (ROOT / "20261210-162426-双摄骨骼.zip").exists():
        dual_path = ROOT / "20261210-162426-双摄骨骼.zip"
    if dual_path is not None and dual_path.exists():
        extra_windows = list(dual_capture_windows(dual_path))

    combined = windows + synthetic + extra_windows
    with tempfile.TemporaryDirectory() as tmp:
        all_filtered = kalman(combined, Path(tmp))

    n_astra = len(windows)
    n_syn = len(synthetic)
    filtered = all_filtered[:n_astra]
    syn_filtered = all_filtered[n_astra : n_astra + n_syn]

    estimates = predictions(windows, weights, legacy_weights, filtered)
    report = score_recording_windows(windows, estimates)
    synthetic_report["results"] = occlusion_metrics(
        synthetic, masks, predictions(synthetic, weights, legacy_weights, syn_filtered)
    )

    dual_report = None
    if extra_windows:
        dual_filtered = all_filtered[n_astra + n_syn :]
        dual_estimates = predictions(extra_windows, weights, legacy_weights, dual_filtered)
        dual_report = {
            "windows": {s: sum(w[0] == s for w in extra_windows) for s in ("P1", "P2")},
            "results": score_recording_windows(extra_windows, dual_estimates),
        }

    args.output.mkdir(parents=True, exist_ok=True)
    raw_weights = b"".join(w.astype("<f4").tobytes() for w in weights)
    (args.output / "pose-mlp.bin").write_bytes(raw_weights)
    unity_weights = ROOT / "unity/Assets/Resources/DollFight/PosePrediction/pose-mlp.bytes"
    if unity_weights.parent.exists():
        unity_weights.write_bytes(raw_weights)

    first_mot, first_ctx, first_meta = manifold_features(windows[0][1], windows[0][2])
    first_bm = first_mot[None]
    first_bc = first_ctx[None]
    first_bmeta = _stack_metas([first_meta])
    manifold_predict_batch(first_bm, first_bc, first_bmeta, weights)
    started = time.perf_counter()
    for _ in range(1000):
        manifold_predict_batch(first_bm, first_bc, first_bmeta, weights)

    stats = dict(
        model="DCT-Manifold-siMLPe",
        clips=clips,
        windows={k: len(v[0]) for k, v in splits.items()},
        test_windows={s: sum(w[0] == s for w in windows) for s in ("P1", "P2")},
        selected_epoch=epoch,
        cmu_validation_mpjpe_mm=val_mpjpe_mm,
        parameters=sum(w.size for w in weights),
        numpy_forward_ms=(time.perf_counter() - started) * 1000 / 1000,
        test_sha256={
            path.name: hashlib.sha256(path.read_bytes()).hexdigest()
            for path in sorted((ROOT / "tools/hand_tracking").glob("P[12]-joints.csv"))
        },
        results=report,
        named_occlusion=synthetic_report,
    )
    if dual_report is not None:
        stats["dual_capture_20261210"] = dual_report

    data = json.dumps(stats, ensure_ascii=False, indent=2)
    (args.output / "results.json").write_text(data + "\n", encoding="utf-8")
    print(data)


if __name__ == "__main__":
    main()
