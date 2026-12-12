"""Reads the body skeleton that the bridge mirrors to the hand tracker.

The bridge already publishes ``dollfight-body-1`` to Unity on port 7001. With
``--mirror-port`` it sends the same datagram here, which gives the hand tracker
the left/right wrist positions it needs to pair a detected hand with the arm it
actually belongs to. Without this, MediaPipe handedness alone decides left vs
right, and a mirrored image would silently drive the wrong hand.
"""

from __future__ import annotations

import json
import socket
import time

from rgb_recovery import usable_native_torso

# Astra joint ids: 4 = left hand (wrist), 7 = right hand (wrist), 16/17 the
# extra wrist joints that sit just below them.
LEFT_HAND = 4
RIGHT_HAND = 7
LEFT_WRIST = 16
RIGHT_WRIST = 17

# How long the pinned person may be missing from the frame before another one
# is followed instead. Two people are routinely in shot; picking the other one
# for a single frame and picking back moves the whole skeleton onto them and
# back, which reads as a second arm appearing beside the first.
BODY_GRACE = 0.45
NEAR_PELVIS_MM = 750.0
NEAR_PELVIS_Y_MM = 550.0
PLAY_ZONE_Z = (1500.0, 3400.0)
PLAY_ZONE_X_RATIO = 0.45


class BodyFeed:
    """Non-blocking reader for the mirrored body datagrams."""

    def __init__(self, port: int = 7012, timeout: float = 0.5):
        self.timeout = float(timeout)
        self.socket = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
        self.socket.bind(("127.0.0.1", int(port)))
        self.socket.setblocking(False)
        self.port = self.socket.getsockname()[1]
        self.frame = None
        self.updated_at = 0.0
        self.received = 0
        # Which body this feed is following. The SDK reports every person it can
        # see, and their order in ``bodies`` is not stable; picking the first one
        # every frame makes the skeleton jump to whoever happens to come first.
        # The Unity receiver pins an id for the same reason, so this does too.
        self.body_id = 0
        self.session = None
        self.body = None
        # Set for the frame on which the followed person changed. The preview
        # throws away held pixels when it sees this: those belong to the body
        # that was followed before, and drawing them next to the new one is
        # exactly what an extra limb looks like.
        self.switched = False
        self._last_seen = 0.0
        self._last_torso_mm: tuple[float, float, float] | None = None
        self._other_people = set()
        # How many people the SDK reported as tracked in the last frame. Shown
        # in the preview: with two people in shot, a skeleton that moves to the
        # other one is a selection problem, not a coordinate problem.
        self.tracked_count = 0

    def poll(self) -> bool:
        """Drain the socket; return True when a new body frame arrived."""
        got = False
        # One poll can carry several frames; a switch on any of them matters to
        # the caller, so the flag accumulates until the next poll instead of
        # being cleared by the frame that follows it.
        self.switched = False
        while True:
            try:
                datagram, _ = self.socket.recvfrom(65535)
            except (BlockingIOError, InterruptedError):
                break
            except OSError:
                break
            try:
                message = json.loads(datagram)
            except (UnicodeDecodeError, json.JSONDecodeError):
                continue
            if not isinstance(message, dict) or message.get("version") != 1:
                continue
            if not isinstance(message.get("bodies"), list):
                continue
            # A new session means the bridge restarted, so any id pinned from the
            # previous one refers to nobody - and any pixel the preview is
            # holding belongs to a skeleton that no longer exists.
            if message.get("session") != self.session:
                if self.session is not None:
                    self.switched = True
                self.session = message.get("session")
                self.body_id = 0
                self.body = None
                self._last_torso_mm = None
                self._other_people.clear()
            self.frame = message
            self.body = self._select_body(message)
            self.updated_at = time.perf_counter()
            self.received += 1
            got = True
        return got

    def is_fresh(self) -> bool:
        return self.frame is not None and time.perf_counter() - self.updated_at <= self.timeout

    def _tracked_body(self):
        return self.body if self.is_fresh() else None

    def _select_body(self, message):
        """Pin one body for as long as it is there, the way Unity does.

        The previous id wins while that person is still tracked. While they are
        missing - one frame, or a turn away from the camera - the last body is
        kept for ``BODY_GRACE`` instead of jumping to whoever else is in shot:
        a tracker that alternates between two people draws one skeleton that
        teleports and another that grows an arm. Only when the person is really
        gone is the one with the most confirmed joints followed, and the preview
        is told the skeleton it holds no longer applies.
        """
        bodies = message.get("bodies") or []
        tracked = [
            body for body in bodies if isinstance(body, dict) and body.get("status") in (2, 3)
        ]
        self.tracked_count = len(tracked)
        now = time.perf_counter()
        chosen = None
        if self.body_id:
            for body in tracked:
                if self._id_of(body) == self.body_id:
                    self._other_people = {
                        self._id_of(other) for other in tracked if other is not body
                    }
                    self._last_seen = now
                    torso = self._torso_mm(body)
                    if torso is not None:
                        self._last_torso_mm = torso
                    return body
            if self.body is not None and now - self._last_seen < BODY_GRACE:
                # A new nearby ID can be the fighter reappearing after a turn. An ID
                # already visible alongside the fighter belongs to a different person.
                nearby = []
                for candidate in tracked:
                    torso = self._torso_mm(candidate)
                    if (
                        self._id_of(candidate) in self._other_people
                        or torso is None
                        or self._last_torso_mm is None
                        or not usable_native_torso(candidate)
                    ):
                        continue
                    dx, dy, dz = (a - b for a, b in zip(torso, self._last_torso_mm, strict=True))
                    distance = dx * dx + dz * dz
                    if distance <= NEAR_PELVIS_MM**2 and abs(dy) <= NEAR_PELVIS_Y_MM:
                        nearby.append((distance, self._id_of(candidate), candidate))
                if not nearby:
                    return self.body
                chosen = min(nearby, key=lambda item: item[:2])[2]
        if not tracked:
            self.body_id = 0
            self.body = None
            if now - self._last_seen >= 3.5:
                self._last_torso_mm = None
            return None
        if chosen is None:
            chosen = max(tracked, key=self._presence)
        self._other_people = {self._id_of(other) for other in tracked if other is not chosen}
        previous = self.body_id
        self.body_id = self._id_of(chosen)
        if previous and previous != self.body_id:
            self.switched = True
        self._last_seen = now
        torso = self._torso_mm(chosen)
        if torso is not None:
            self._last_torso_mm = torso
        return chosen

    def _presence(self, body) -> tuple[int, int, int, float, int]:
        """Rank candidates: 0.75 m pelvis proximity -> play-zone -> sure joints.

        Matches Unity AstraSkeletonReceiver's three-tier selection so foreground
        passers-by (e.g. 1.35 m) or off-axis bystanders cannot steal focus, and
        a mid-spin SDK ID reassignment stays locked onto the active fighter.
        """
        joints = [j for j in body.get("joints") or [] if isinstance(j, dict)]
        sure = sum(1 for j in joints if int(j.get("status") or 0) >= 2)
        depths = [float((j.get("position") or {}).get("z") or 0.0) for j in joints]
        depths = [z for z in depths if z > 1.0]
        mean_z = sum(depths) / len(depths) if depths else float("inf")
        near = 0
        zone = 0
        torso = self._torso_mm(body)
        if torso is not None:
            tx, ty, tz = torso
            if self._last_torso_mm is not None:
                lx, ly, lz = self._last_torso_mm
                horiz_sq = (tx - lx) ** 2 + (tz - lz) ** 2
                if horiz_sq <= NEAR_PELVIS_MM**2 and abs(ty - ly) <= NEAR_PELVIS_Y_MM:
                    near = 1
            if PLAY_ZONE_Z[0] <= tz <= PLAY_ZONE_Z[1]:
                zone = 2 if abs(tx) <= PLAY_ZONE_X_RATIO * tz else 1
        return near, zone, sure, -mean_z, -self._id_of(body)

    @staticmethod
    def _torso_mm(body) -> tuple[float, float, float] | None:
        by_type = {}
        for j in body.get("joints") or []:
            if isinstance(j, dict) and int(j.get("status") or 0) > 0:
                try:
                    by_type[int(j.get("type"))] = j.get("position") or {}
                except (TypeError, ValueError):
                    continue
        for kind in (9, 8, 1):
            pos = by_type.get(kind)
            if isinstance(pos, dict):
                try:
                    x, y, z = float(pos["x"]), float(pos["y"]), float(pos["z"])
                    if z > 100.0:
                        return (x, y, z)
                except (KeyError, TypeError, ValueError):
                    continue
        return None

    @staticmethod
    def _id_of(body) -> int:
        try:
            return int(body.get("id") or 0)
        except (TypeError, ValueError):
            return 0

    def tracked_bodies(self) -> list[dict]:
        """Every body the SDK is tracking right now, selection aside.

        ``screens`` gives the one body this feed pinned. When the skeleton is
        drawn somewhere the player is not, the first question is whether the
        sensor reported a second person - a reflection in a window, a chair the
        depth image reads as a torso, or the same body twice while a track
        starts. That question cannot be answered from the selected body alone,
        so this exposes the whole list.
        """
        frame = self.frame if self.is_fresh() else None
        if frame is None:
            return []
        return [
            body
            for body in frame.get("bodies") or []
            if isinstance(body, dict) and body.get("status") in (2, 3)
        ]

    def summary(self) -> list[dict]:
        """One flat row per tracked body, for tracing what the preview drew.

        World position in millimetres and the SDK's own pixel are both here on
        purpose: with the two in the same row, "is the projection or the data
        wrong" is arithmetic instead of opinion.
        """
        rows = []
        for body in self.tracked_bodies():
            joints = {}
            for joint in body.get("joints") or []:
                if isinstance(joint, dict):
                    try:
                        joints[int(joint.get("type"))] = joint
                    except (TypeError, ValueError):
                        continue
            usable = [
                j
                for j in joints.values()
                if int(j.get("status") or 0) >= 2
                and isinstance(j.get("position"), dict)
                and j["position"].get("z")
            ]
            if not usable:
                rows.append(
                    dict(
                        id=self._id_of(body),
                        status=body.get("status"),
                        joints=0,
                        mean_z=0.0,
                        mean_x=0.0,
                        torso=None,
                    )
                )
                continue
            mean_z = sum(float(j["position"]["z"]) for j in usable) / len(usable)
            mean_x = sum(float(j["position"]["x"]) for j in usable) / len(usable)
            torso = joints.get(8)
            entry = dict(
                id=self._id_of(body),
                status=body.get("status"),
                joints=len(usable),
                mean_z=mean_z,
                mean_x=mean_x,
                torso=None,
            )
            if torso and isinstance(torso.get("position"), dict):
                screen = torso.get("screen") or {}
                entry["torso"] = dict(
                    x=float(torso["position"].get("x", 0.0)),
                    y=float(torso["position"].get("y", 0.0)),
                    z=float(torso["position"].get("z", 0.0)),
                    u=float(screen.get("x", 0.0)) if screen.get("ok") else None,
                    v=float(screen.get("y", 0.0)) if screen.get("ok") else None,
                )
            rows.append(entry)
        return rows

    def joint_rows(self) -> list[dict]:
        """One row per joint of the pinned body, exactly as it arrived.

        ``summary`` answers "which body is this"; this answers "which joint is
        moving". Both the pixel and the 3D position are kept because they fail
        differently: a joint whose *position* spikes but whose pixel stays put
        was drawn from a different source than one whose pixel jumps with it.
        ``status`` is the sensor's own confidence, so a joint that blinks can be
        blamed on the tracker instead of on the drawing code.
        """
        body = self._tracked_body()
        if body is None:
            return []
        rows = []
        for joint in body.get("joints") or []:
            if not isinstance(joint, dict):
                continue
            try:
                kind = int(joint.get("type"))
            except (TypeError, ValueError):
                continue
            screen = joint.get("screen") or {}
            ok = isinstance(screen, dict) and bool(screen.get("ok"))
            # The sensor's own pixel, next to the one the bridge drew. When the
            # two disagree about how much a joint moved, the drawing is not the
            # thing that moved.
            depth = joint.get("depth") or {}
            depth_ok = isinstance(depth, dict) and bool(depth.get("ok"))
            position = joint.get("position") or {}
            rows.append(
                dict(
                    id=self._id_of(body),
                    type=kind,
                    status=int(joint.get("status") or 0),
                    u=float(screen["x"]) if ok else None,
                    v=float(screen["y"]) if ok else None,
                    du=float(depth["x"]) if depth_ok else None,
                    dv=float(depth["y"]) if depth_ok else None,
                    x=float(position.get("x", 0.0)),
                    y=float(position.get("y", 0.0)),
                    z=float(position.get("z", 0.0)),
                )
            )
        return rows

    def screen_size(self) -> tuple[int, int]:
        """Pixel size of the image the joints were projected into.

        The bridge reports it per frame; 640x480 is the Astra depth grid the
        body tracker runs on, used only when an older bridge omits the field.
        """
        frame = self.frame if self.is_fresh() else {}
        screen = (frame or {}).get("screen") or {}
        try:
            width, height = int(screen.get("width", 0)), int(screen.get("height", 0))
        except (TypeError, ValueError):
            return (640, 480)
        return (width, height) if width > 0 and height > 0 else (640, 480)

    def screens(self, min_status: int = 1) -> dict[int, tuple[float, float]]:
        """Every tracked joint as ``{type: (u, v)}`` in image pixels.

        These come from the sensor's own projection of each joint, so they line
        up with the picture without any intrinsics or axis guessing on this
        side. Joints the SDK did not project are left out; so are joints sitting
        outside the image, because a dot on the border reads as a tracked joint
        that has gone somewhere it cannot be.

        ``min_status`` is the confidence a joint needs to count. The default
        keeps low-confidence joints, which is what the receiver in Unity uses.
        The preview asks for both lists and hands them to ``overlay.JointTrack``:
        the confident pixels are drawn as measurements, and the low-confidence
        ones - the tracker's own body model, which is what the arm flies out to
        the side on - are drawn dimmer but still where the model puts them.
        """
        body = self._tracked_body()
        if body is None:
            return {}
        width, height = self.screen_size()
        found: dict[int, tuple[float, float]] = {}
        for joint in body.get("joints") or []:
            if not isinstance(joint, dict):
                continue
            try:
                kind = int(joint.get("type"))
            except (TypeError, ValueError):
                continue
            if int(joint.get("status") or 0) < min_status:
                continue
            screen = joint.get("screen") or {}
            if not isinstance(screen, dict) or not screen.get("ok"):
                continue
            try:
                u, v = float(screen["x"]), float(screen["y"])
            except (KeyError, TypeError, ValueError):
                continue
            if 0.0 <= u < width and 0.0 <= v < height:
                found[kind] = (u, v)
        return found

    def joint(self, joint_type: int, min_status: int = 1):
        """World position (mm) on the selected body at the requested confidence."""
        body = self._tracked_body()
        if body is None:
            return None
        for joint in body.get("joints") or []:
            if not isinstance(joint, dict) or joint.get("type") != joint_type:
                continue
            if int(joint.get("status") or 0) < min_status:
                return None
            position = joint.get("position") or {}
            try:
                return (float(position["x"]), float(position["y"]), float(position["z"]))
            except (KeyError, TypeError, ValueError):
                return None
        return None

    def joints(self) -> dict[int, tuple[float, float, float]]:
        """Every tracked joint as ``{type: (x, y, z)}`` in millimetres.

        Untracked and malformed joints are left out instead of being given a
        placeholder position: the preview draws what the receiver would accept,
        so a joint that disappears here is one Unity would have ignored too.
        """
        body = self._tracked_body()
        if body is None:
            return {}
        found: dict[int, tuple[float, float, float]] = {}
        for joint in body.get("joints") or []:
            if not isinstance(joint, dict):
                continue
            try:
                kind = int(joint.get("type"))
            except (TypeError, ValueError):
                continue
            if int(joint.get("status") or 0) < 1:
                continue
            position = joint.get("position") or {}
            try:
                values = (float(position["x"]), float(position["y"]), float(position["z"]))
            except (KeyError, TypeError, ValueError):
                continue
            found[kind] = values
        return found

    def hand(self, side: str):
        """Wrist position for ``"Left"``/``"Right"``; falls back to the extra wrist joint."""
        if side == "Left":
            return self.joint(LEFT_HAND) or self.joint(LEFT_WRIST)
        if side == "Right":
            return self.joint(RIGHT_HAND) or self.joint(RIGHT_WRIST)
        raise ValueError(f"side must be Left or Right, got {side!r}")

    def close(self) -> None:
        try:
            self.socket.close()
        except OSError:
            pass

    def __enter__(self) -> BodyFeed:
        return self

    def __exit__(self, *_) -> None:
        self.close()
