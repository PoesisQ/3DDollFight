"""Live hand tracking for DollFight.

Reads colour frames (from the bridge's colour feed, or from the camera's own
UVC interface with ``--uvc-ordinal``), turns each detected hand into a 21-joint
skeleton expressed in the wrist's own frame, and sends ``dollfight-hands-3``
datagrams to Unity. The body skeleton mirrored on the second port tells us
which wrist each hand belongs to, so left/right can never be swapped by a
mirrored image.

Typical use, after the bridge has been built:

    python run.py --start-bridge          # one camera, colour from the bridge
    python run.py --uvc-ordinal 1         # one camera of a two-camera rig

Stop the sender inside the Unity panel first, because one process owns the Astra
camera at a time.
"""

from __future__ import annotations

import argparse
import math
import os
import socket
import subprocess
import sys
import time
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

import body_orientation
import curls as curl_module
import hand3d
import numpy as np
import overlay
import protocol
import skeleton
from bodyfeed import BodyFeed
from feed import ColorFeed, ColorFeedError, UvcFeed, astra_uvc_indices, directshow_names
from preview import PreviewWindow
from rgb_recovery import BodyRecovery, usable_native_torso
from tracker import HandTracker

REPO_ROOT = Path(__file__).resolve().parents[2]
BRIDGE_DIR = REPO_ROOT / "integrations" / "astra-unity-bridge" / "build/bin/Release"
DEFAULT_BRIDGE = BRIDGE_DIR / "AstraUnityBridge.exe"

# How long a hand has to stay lost before its state is thrown away. The palm's
# width, its tilt and its fingers all take seconds to re-learn, and dropping
# them on the first frame a fist hides behind the body makes the hand twitch
# open and re-lock on every occlusion.
HAND_GRACE = 1.0

# How long the last solved pose is re-sent when a frame cannot be solved. Short
# enough that a hand which really left the frame still goes away, long enough to
# cover the handful of frames a fist or an edge-on palm produces. Not re-sending
# anything is what makes the receiver ease the wrist to its bind pose and back.
#
# Measured on the 2026-11-11 crossed-arms recording: the detector loses *both*
# hands for up to 2.4 seconds while the palms overlap, so 0.4 s of cover ran out
# in the middle of the gesture and the receiver relaxed both hands to the bind
# pose before re-acquiring them - the "it glitches and does the opposite of my
# hand" report. The receiver now holds a hand it has seen within the last 2.5 s
# instead of relaxing it, so this only has to cover the gap up to the point where
# the pose stops being re-sent at all; 1.5 s keeps the two windows ordered.
HAND_HOLD = 1.5

# Image components (x right, y down, z into the scene) to the receiver's axes
# (x right, y up, z into the scene). A 180 degree turn about x, so the three
# axes stay a right-handed set and ``z == x cross y`` still holds.
WIRE_TO_UNITY = np.array([1.0, -1.0, -1.0])


def parse_args() -> argparse.Namespace:
    parser = argparse.ArgumentParser(description="Astra colour -> hand skeleton -> Unity UDP")
    parser.add_argument("--color-port", type=int, default=7005, help="bridge colour TCP port")
    parser.add_argument(
        "--uvc-ordinal",
        type=int,
        default=0,
        help="read colour from the camera's UVC interface instead: 1 = first Astra, 2 = second",
    )
    parser.add_argument(
        "--uvc-index",
        type=int,
        default=-1,
        help="DirectShow index of this rig's camera, overrides --uvc-ordinal",
    )
    parser.add_argument("--hand-port", type=int, default=7011, help="Unity hand UDP port")
    parser.add_argument(
        "--body-port",
        type=int,
        default=7012,
        help="mirrored body UDP port; 0 disables wrist pairing",
    )
    parser.add_argument("--host", default="127.0.0.1", help="Unity address")
    parser.add_argument(
        "--wrist-depth-port",
        type=int,
        default=0,
        help="paired local Astra depth/segmentation feed for lost wrists",
    )
    parser.add_argument(
        "--device",
        default="",
        help="Astra stream set for --start-bridge, e.g. device/sensor0; empty means device/default",
    )
    parser.add_argument(
        "--label",
        default="",
        help="name for this rig, e.g. P1; prefixes the window title and every log line",
    )
    parser.add_argument(
        "--start-bridge", action="store_true", help="launch AstraUnityBridge with --color-port"
    )
    parser.add_argument(
        "--bridge", type=Path, default=DEFAULT_BRIDGE, help="AstraUnityBridge.exe path"
    )
    parser.add_argument(
        "--license", type=Path, default=None, help="Orbbec body tracking license file"
    )
    parser.add_argument(
        "--mirror",
        action=argparse.BooleanOptionalAction,
        default=True,
        help="swap MediaPipe handedness (Astra colour is not mirrored)",
    )
    parser.add_argument("--preview", action="store_true", help="show a local window with landmarks")
    parser.add_argument(
        "--preview-offset-x",
        type=float,
        default=0.0,
        help="body overlay horizontal offset in pixels",
    )
    parser.add_argument(
        "--preview-offset-y", type=float, default=0.0, help="body overlay vertical offset in pixels"
    )
    parser.add_argument(
        "--preview-scale-x", type=float, default=1.0, help="body overlay horizontal scale"
    )
    parser.add_argument(
        "--preview-scale-y", type=float, default=1.0, help="body overlay vertical scale"
    )
    parser.add_argument(
        "--trace",
        default="",
        help="write one CSV row per tracked body per frame, for diagnosing a skeleton that "
        "is not drawn on its player: world position, the SDK's own pixel, and what "
        "--project-world would compute from the world position",
    )
    parser.add_argument(
        "--trace-joints",
        default="",
        help="write one CSV row per joint per frame (type, status, pixel, world position). "
        "The body trace says where the person is; this one says which joint is jumping "
        "and whether it jumped because its 3D position moved or because the sensor "
        "dropped it to low confidence.",
    )
    parser.add_argument(
        "--min-confidence", type=float, default=0.5, help="drop hands below this score"
    )
    parser.add_argument(
        "--pose-every",
        type=int,
        default=2,
        help="run RGB 360-degree body orientation every N frames; 0 disables",
    )
    parser.add_argument(
        "--pose-model",
        type=Path,
        default=None,
        help="optional MediaPipe pose_landmarker .task file for front/back yaw",
    )
    parser.add_argument(
        "--trace-hands",
        default="",
        help="write one CSV row per hand per frame: the palm axes that go on the wire, "
        "the curl the fist gate reads, and whether the body skeleton still had a wrist "
        "for that arm. A wrist that snaps can then be traced to the axis that snapped "
        "instead of being guessed at from a recording of the avatar.",
    )
    return parser.parse_args()


def resolve_license(explicit: Path | None) -> Path | None:
    """Find the body-tracking license the same way the Unity panel does.

    Order: --license, ASTRA_BODY_LICENSE, then $ASTRA_LAB_ENV/astra-body-license.txt.
    The bridge itself only understands --license, so the lookup has to happen here.
    """
    if explicit is not None:
        return explicit
    value = os.environ.get("ASTRA_BODY_LICENSE", "").strip()
    if value:
        candidate = Path(value)
        if candidate.is_file():
            return candidate
        print(f"ASTRA_BODY_LICENSE 指向的文件不存在：{value}")
    lab = os.environ.get("ASTRA_LAB_ENV", "").strip()
    if lab:
        candidate = Path(lab) / "astra-body-license.txt"
        if candidate.is_file():
            return candidate
    return None


def _colour_port_taken(port: int) -> bool:
    """True when something is still listening on the bridge's colour port."""
    with socket.socket(socket.AF_INET, socket.SOCK_STREAM) as probe:
        probe.settimeout(0.3)
        return probe.connect_ex(("127.0.0.1", port)) == 0


def start_bridge(args: argparse.Namespace) -> subprocess.Popen:
    if not args.bridge.exists():
        raise SystemExit(f"找不到发送程序：{args.bridge}\n先运行 Build-Bridge.cmd")

    license_path = resolve_license(args.license)

    def launch(mirror: bool) -> subprocess.Popen:
        # With --uvc-ordinal the picture comes from the camera's own UVC
        # interface, so the bridge must NOT open a colour stream: two raw RGB
        # streams plus two depth streams saturate a shared USB 2.0 hub and the
        # loser ends up publishing all-zero frames.
        command = (
            [str(args.bridge)]
            if uses_uvc(args)
            else [str(args.bridge), "--color-port", str(args.color_port)]
        )
        if mirror and args.body_port > 0:
            command += ["--mirror-port", str(args.body_port)]
        if mirror and args.body_port > 0 and uses_uvc(args) and args.wrist_depth_port:
            command += ["--wrist-depth-port", str(args.wrist_depth_port)]
        # Without this every bridge opens device/default, and two rigs would
        # fight over whichever camera the SDK enumerates first.
        if args.device:
            command += ["--device", args.device]
        if args.label:
            command += ["--label", args.label]
        if license_path:
            command += ["--license", str(license_path)]
        return subprocess.Popen(command, cwd=str(args.bridge.parent))

    if license_path:
        print(f"使用身体跟踪授权：{license_path}")
    else:
        print("未找到授权文件，按 SDK 内置试用运行（与 Unity「启动摄像头」一致）。")

    process = launch(mirror=True)
    time.sleep(1.5)
    if process.poll() is not None and args.body_port > 0:
        # Two different faults produce the same "exited immediately": an older
        # build that does not know --mirror-port, and a port already held by a
        # previous bridge. Relaunching hides the second one - the retry fails
        # the same way, and the message ends up blaming the flag while the real
        # cause is a leftover process still holding the camera.
        if not uses_uvc(args) and _colour_port_taken(args.color_port):
            raise SystemExit(
                f"彩色端口 {args.color_port} 已被占用：上一次的发送程序还在运行，"
                "摄像头仍被它占着。先在任务管理器结束 AstraUnityBridge.exe，再重试。"
            )
        # Older builds do not know --mirror-port. Keep running without wrist
        # pairing instead of failing the whole hand pipeline.
        print(
            "发送程序不支持 --mirror-port（可能是旧构建），本次不镜像身体报文；"
            "重新运行 Build-Bridge.cmd 后左右手配对才会生效。"
        )
        args.body_port = 0
        process = launch(mirror=False)
        time.sleep(1.5)
    if process.poll() is not None:
        raise SystemExit("发送程序启动失败，检查摄像头是否被其他程序占用。")
    return process


def uses_uvc(args: argparse.Namespace) -> bool:
    """True when this rig takes its picture from the camera's own UVC interface."""
    return args.uvc_ordinal > 0 or args.uvc_index >= 0


def local_preview_order() -> tuple[int, int] | None:
    """Optional P1/P2 UVC ordinals for this Windows account and USB setup."""
    local = os.getenv("LOCALAPPDATA")
    if not local:
        return None
    path = Path(local) / "3DDollFight" / "preview-cameras.txt"
    try:
        first, second = map(int, path.read_text(encoding="utf-8-sig").split(","))
        if min(first, second) < 1 or first == second:
            raise ValueError
        return first, second
    except FileNotFoundError:
        return None
    except (OSError, ValueError):
        print(f"无法读取本机彩色配对 {path}，沿用启动参数。文件格式示例：2,1")
        return None


def connect_uvc(args: argparse.Namespace) -> UvcFeed:
    """Open this rig's UVC camera, riding out the USB resets a bridge causes.

    Two things happen while the bridges come up: the SDK resets the whole USB
    device (the colour handle then opens but yields nothing), and for twenty
    seconds or so a camera can drop out of the DirectShow list altogether.
    Both are transient. Failing on the first try is what made a preview window
    vanish without a word, so this keeps knocking for twenty-five seconds.
    """
    index = args.uvc_index
    ordinal = required = args.uvc_ordinal
    if index < 0 and ordinal > 0 and args.label in ("P1", "P2"):
        order = local_preview_order()
        if order is not None:
            ordinal = order[0 if args.label == "P1" else 1]
            # A temporarily missing interface changes the ordinals of the others.
            required = max(order)
            print(f"本机双摄配对 {args.label}：使用第 {ordinal} 台 Astra 彩色摄像头。")
    deadline = time.time() + 25.0
    last = None
    while True:
        try:
            if args.uvc_index < 0:
                cameras = astra_uvc_indices()
                if not cameras:
                    names = directshow_names()
                    if not names:
                        raise SystemExit(
                            "读不到 DirectShow 摄像头名称（缺 pygrabber）："
                            "在 tools\\hand_tracking 下运行 install.cmd，"
                            "或用 --uvc-index 指定索引。"
                        )
                    raise ColorFeedError(
                        "没有认出 Astra 彩色摄像头（当前：" + "、".join(names) + "）"
                    )
                if required > len(cameras):
                    raise ColorFeedError(
                        f"现在只认出 {len(cameras)} 台 Astra 彩色摄像头，等第 {required} 台"
                    )
                index = cameras[ordinal - 1]
            feed = UvcFeed(index)
            feed.connect()
            print(f"彩色来自 UVC 摄像头 {index}（MJPG {feed.width}×{feed.height}@{feed.fps}）")
            return feed
        except ColorFeedError as error:
            last = error
        except Exception as error:  # noqa: BLE001 - cv2 raises its own errors
            last = ColorFeedError(str(error))
        if time.time() >= deadline:
            break
        time.sleep(0.7)
    raise SystemExit(
        f"{last}\n等了 25 秒仍打不开摄像头 {index}："
        "确认没有别的程序（另一个预览窗口、Unity、相机 App）占着它，"
        "或者把那台相机拔下来等 5 秒再插。"
    )


def connect_feed(port: int, attempts: int = 40) -> ColorFeed:
    feed = ColorFeed(port=port)
    for _ in range(attempts):
        try:
            feed.connect()
            return feed
        except OSError:
            time.sleep(0.25)
    raise SystemExit(f"连接不上彩色流 127.0.0.1:{port}，确认发送程序已用 --color-port 启动。")


def _screen_x(hand: dict) -> float:
    screen = hand.get("screen")
    if screen is None or len(screen) == 0:
        return 0.5
    return float(np.mean(screen[:, 0]))


# Square-pixel 640x480 focal length fitted to live P1/P2 Astra sensors
# (579.9 and 579.0 px). When factory RGB/IR calibration arrives on the local
# depth channel, wrist_millimetres back-projects through calibration.world_at
# directly so baseline translation and lens intrinsics are exact.
FOCAL_X = 579.5
FOCAL_Y = 579.5
WRIST_GRID = (640.0, 480.0)


def wrist_millimetres(hand: dict, body, side: str, swapped: bool = False, calibration=None):
    """Where this hand is, in the sensor's millimetres.

    The hand packet says how the palm is turned but never where it is, and the
    body tracker is the part that loses both wrists while the hands are held in
    front of the chest - so the avatar's arm had nothing to aim at and froze
    there while the fingers kept moving.

    The palm's pixel is a direct measurement, and the depth is the one number a
    single view cannot give - but the arm's own joints have it, from the wrist
    down to the chest, whichever the tracker still believes. Projecting the
    palm's pixel at that depth puts the hand where the picture shows it: good to
    the depth error of the arm, which is tens of millimetres, instead of the
    half metre the body model can be out by when it answers a wrist it cannot
    see.

    Returns ``None`` when there is no depth to use or no picture position, and
    the receiver then keeps the wrist it had.
    """
    if body is None:
        return None
    screen = hand.get("screen")
    if screen is None or len(screen) == 0:
        return None
    astra_side = ("Right" if side == "Left" else "Left") if swapped else side
    wrist_joint, elbow_joint, shoulder_joint = (16, 3, 2) if astra_side == "Left" else (17, 6, 5)
    depth = None
    for joint in (wrist_joint, elbow_joint, shoulder_joint, 1):
        position = body.joint(joint)
        if position is not None and 200.0 < position[2] < 8000.0:
            depth = float(position[2])
            break
    if depth is None:
        return None
    width, height = WRIST_GRID
    u = float(screen[skeleton.WRIST][0]) * width
    v = float(screen[skeleton.WRIST][1]) * height
    if not (0.0 <= u <= width and 0.0 <= v <= height):
        return None
    if calibration is not None:
        world = calibration.world_at((u, v), depth)
        if world is not None and np.isfinite(world).all():
            return (float(world[0]), float(world[1]), float(world[2]))
    x = (u - width * 0.5) * depth / FOCAL_X
    y = (height * 0.5 - v) * depth / FOCAL_Y
    return (x, y, depth)


def body_joint_status(body, kind: int):
    """The sensor's own confidence for one joint, or "" when there is no body."""
    if body is None:
        return ""
    try:
        rows = body.joint_rows()
    except AttributeError:
        return ""
    for row in rows:
        if row["type"] == kind:
            return row["status"]
    return ""


def wrist_depth_line(entries, body, swapped: bool = False):
    readings = []
    for hand in entries:
        if hand.get("held") or "wrist" not in hand:
            continue
        side = hand["side"]
        astra_side = ("Right" if side == "Left" else "Left") if swapped else side
        joint = 16 if astra_side == "Left" else 17
        source = (
            "surface"
            if hand.get("wristDepthMeasured")
            else ("joint" if body_joint_status(body, joint) == 2 else "estimate")
        )
        readings.append(f"{side[0]} {hand['wrist'][2]:.0f} mm ({source})")
    return "Wrist Z  " + "   ".join(readings) if readings else ""


def trace_hand(handle, when, side, entry, score, grip, resent, body, swapped: bool = False) -> None:
    """One row of ``--trace-hands``: the frame that goes on the wire, plus why.

    The axes are the ones the receiver turns into a wrist rotation, so a hand
    that snapped can be read off here instead of guessed at from a recording of
    the avatar. ``grip`` is what the fist gate decided on, ``curl`` is what the
    receiver will read out of the packet, and ``body_wrist`` says whether the
    body skeleton still had this wrist - 0 is the case the arm solve exists for.
    """
    if handle is None:
        return
    basis = entry.get("basis") or []
    axes = ",".join(format(float(a), ".4f") for a in basis)
    wrist = entry.get("wrist") or []
    where = ",".join(format(float(a), ".1f") for a in wrist) if wrist else ",,"
    astra_side = ("Right" if side == "Left" else "Left") if swapped else side
    handle.write(
        f"{when:.3f},{side},{score:.2f},{grip:.2f},"
        f"{float(np.mean(entry.get('curls') or [0.0])):.2f},{resent},"
        f"{axes},{where},{body_joint_status(body, 16 if astra_side == 'Left' else 17)}\n"
    )
    handle.flush()


def wire_axes(axes) -> list[float]:
    """Flatten the palm frame for the datagram, in the receiver's axes.

    ``hand3d`` builds the frame in image components: x right, y *down*, z into
    the scene. The receiver passes these numbers straight to
    ``Quaternion.LookRotation`` and compares them with a frame it measured on the
    avatar in Unity's world, which is y *up*, z into the scene. So y and z have
    to be flipped on the way out. Both ends were put in one model to settle it:
    leaving the frame unconverted puts the wrist 180 degrees out, which makes the
    avatar show the back of its hand whatever the real palm does, while this
    conversion brings the error to 0 for both hands.

    The 21 joints do not need touching. They live in the hand frame, and a local
    coordinate ``point . axis`` is unchanged when the point and the axis are
    rotated together, so flipping the axes here keeps them valid.
    """
    return [float(v) for axis in axes for v in (axis * WIRE_TO_UNITY)]


def palm_frame(hand: dict):
    """The palm's orientation, straight from MediaPipe's world landmarks.

    These are a learned 3D hand, not a projection of one, so they know how far
    the palm is tipped towards the camera - the one number a single view cannot
    recover from the 2D landmarks. ``hand3d`` used to infer it by comparing the
    palm's width against its length, which needs the hand to have been shown
    flat at least once and is 64 degrees out at the median on the recording
    here, 173 at worst.

    Returns ``None`` when the landmarks are degenerate, and the caller falls
    back to the inferred frame.
    """
    points = np.asarray(hand["points"], dtype=np.float64)
    if points.shape != (skeleton.LANDMARK_COUNT, 3):
        return None
    frame = skeleton.hand_basis(points)
    return None if frame is None else frame[:3]


def palm_millimetres(hand: dict) -> float:
    """Palm length from MediaPipe's world landmarks, for validation only.

    Only the scale is taken from here. The landmarks themselves are the source
    of the palm's orientation now, but their lengths collapse when the palm
    turns, so the number is used to reject frames that cannot be a real hand
    rather than to measure anything.
    """
    points = np.asarray(hand["points"], dtype=np.float64)
    return float(np.linalg.norm(points[skeleton.MIDDLE_MCP] - points[0])) * 1000.0


def palm_facing(hand: dict) -> str:
    """``palm`` / ``back`` / ``edge``, as the 2D landmarks see it.

    ``palm_depth_sign`` says which sign the palm frame's depth has to have; the
    palm normal is ``PALM_SIDE * z``, and a normal pointing along -z (out of the
    scene) is a palm facing the lens. So the product of the two being negative
    is "palm towards the camera", on both hands. Nothing here reads the world
    landmarks - this is the independent opinion the diagnosis needs.

    ASCII because OpenCV's Hershey fonts have no other glyphs.
    """
    screen = hand.get("screen")
    if screen is None:
        return "?"
    along = screen[skeleton.MIDDLE_MCP] - screen[skeleton.WRIST]
    across = screen[skeleton.PINKY_MCP] - screen[skeleton.INDEX_MCP]
    sign = hand3d.palm_depth_sign(across, along)
    if sign == 0.0:
        return "edge"
    return "palm" if sign * hand3d.PALM_SIDE[hand["side"]] < 0.0 else "back"


def split_shared_sides(detected: list[dict], mirrored_back_facing: bool | None = None) -> bool:
    """Give two hands different sides when MediaPipe called both the same one.

    One person has one left hand, but on the 2026-11-11 recording the model
    returns two right hands on 228 of 2123 frames - a tenth of them - and
    exactly around the poses this session was about. That frame then carries
    two entries for the right wrist and none for the left: the receiver drives
    the right hand twice and, finding no left hand at all, eases the left wrist
    to its bind pose. It reads as one hand flapping while the other hangs.

    ``assign_sides`` already corrects this from the body's wrists, but it needs
    both wrists to be tracked; when the hands are up in front of the chest that
    is exactly what the body pass tends to lose. When ``mirrored_back_facing``
    is provided for Astra/UVC's selfie-mirrored feed, front-facing puts ``Left``
    at smaller ``u`` and back-facing puts ``Right`` at smaller ``u``.
    """
    if len(detected) != 2 or detected[0]["side"] != detected[1]["side"]:
        return False
    first, second = sorted(detected, key=_screen_x)
    if mirrored_back_facing is False:
        first["side"], second["side"] = "Left", "Right"
    else:
        first["side"], second["side"] = "Right", "Left"
    return True


def assign_sides(detected: list[dict], body: BodyFeed | None, swapped: bool = False) -> bool:
    """Pair two detected hands with the body's two wrists, in place.

    Astra's +x is the camera's right and image x grows to the right, so the
    wrist with the larger x is the hand nearer the right edge. This overrides
    MediaPipe's handedness guess, which assumes a mirrored selfie image and is
    therefore systematically swapped for an unmirrored depth camera.
    """
    if len(detected) != 2 or body is None or not body.is_fresh():
        return False
    left, right = body.hand("Left"), body.hand("Right")
    if not left or not right or abs(left[0] - right[0]) < 40.0:
        return False
    ordered = sorted(detected, key=_screen_x)
    first, second = ("Right", "Left") if left[0] > right[0] else ("Left", "Right")
    if swapped:
        first, second = second, first
    ordered[0]["side"], ordered[1]["side"] = first, second
    return True


WRIST_FROM_PALM = ((16, 3, 2), (17, 6, 5))  # (wrist joint, its elbow, its shoulder)
# How far a palm may sit from the shoulder it is nearest, in upper arms.
#
# Not in pixels. The same hanging arm measured 285 px on the 11-29 10:10
# recording, where the player fills the frame, and 200 px on the 11-16 one,
# where they do not; the 220 px this used to be therefore rejected every palm
# as soon as the player stood at the distance they actually play at. What was
# drawn instead was the body model's wrist, which trails the hand and sits out
# past it - the arm that will not keep up when the hand swings. Four upper
# arms is well past anything one person's own arm can span, so the only thing
# this still rejects is another body's hand in shot, which is all it was for.
WRIST_REACH = 4.0
WRIST_REACH_MIN = 320.0  # px; only used when the legs are out of frame
# A wrist-to-knuckle vector shorter than this in pixels has collapsed towards
# the lens: the palm is pointing at the camera and cannot say which way the
# forearm runs. Eight pixels is about a tenth of a palm seen face on.
PALM_AIM_MIN = 9.0


def wrists_from_palms(points, stale, hands, width, height):
    """Draw each wrist on the palm tracker's wrist, not on the body model's guess.

    Arms stretched out to the sides are where this sensor gives up: on the
    16:11 recording P2 reported 14 of 19 joints for the whole T-pose, both
    wrists among the missing five, so the preview kept drawing the last
    confident wrist and the forearms ended up pointing into the air. The palm
    tracker sees those same hands on those same frames, so its wrist landmark
    is the better answer for those two pixels.

    The body model's wrist is not trusted even when it is reported as tracked.
    In the 16:36 T-pose it was marked confident and still drew 70 px below the
    hand, because the tracker answers a wrist it cannot see with an arm it
    solves from the shoulder; the palm has a direct measurement, so it wins
    whenever a hand is attached to that elbow.

    Which arm a palm belongs to is decided by which shoulder it is nearest, not
    by the handedness label - two arms are 300 px apart, so that cannot be
    confused, and it stays right whatever MediaPipe calls the hand. The shoulder
    is what the choice hangs on because it is the one joint of the arm that does
    not move with the pose: with both palms on the chest the two elbows sit
    20 px apart inside the ribcage, so an elbow-based choice can hand one palm
    to the other arm, and requiring an elbow at all left every wrist unclaimed
    when the sensor had given up on it.

    Returns the pixels, the joints that are held rather than measured, the
    wrists this frame's palms measured, and ``{wrist joint: (dx, dy, palm)}`` -
    the knuckle-to-wrist unit vector and the palm's length in pixels. That
    vector is what lets the arm be solved instead of copied: see ``ArmSolver``.
    """
    claims = []
    for index, hand in enumerate(hands):
        screen = hand.get("screen")
        if screen is None or len(screen) == 0:
            continue
        wx = float(screen[skeleton.WRIST][0]) * width
        wy = float(screen[skeleton.WRIST][1]) * height
        # Wrist minus knuckles, i.e. the forearm's direction as the picture
        # shows it, pointing away from the hand.
        kx = float(screen[skeleton.MIDDLE_MCP][0]) * width
        ky = float(screen[skeleton.MIDDLE_MCP][1]) * height
        dx, dy = wx - kx, wy - ky
        palm = math.hypot(dx, dy)
        aim = (dx / palm, dy / palm, palm) if palm >= PALM_AIM_MIN else None
        # Each palm can only claim the arm whose shoulder is nearest to it: a
        # right hand must not end up drawn on the left arm just because the
        # left hand was not detected this frame.
        options = []
        for joint, elbow, shoulder in WRIST_FROM_PALM:
            anchor = points.get(shoulder) or points.get(elbow)
            if anchor is None:
                continue
            upper = _upper_arm(points, anchor) if shoulder in points else None
            limit = max(WRIST_REACH_MIN, WRIST_REACH * (upper or 0.0))
            options.append((float(math.hypot(wx - anchor[0], wy - anchor[1])), joint, limit))
        if not options:
            continue
        distance, joint, limit = min(options)
        claims.append((distance, index, joint, (wx, wy), aim, limit))
    if not claims:
        return points, stale, frozenset(), {}
    claims.sort(key=lambda claim: claim[0])
    points = dict(points)
    stale = set(stale)
    measured: set[int] = set()
    aims: dict[int, tuple[float, float, float]] = {}
    used: set[int] = set()
    filled: set[int] = set()
    for distance, index, joint, point, aim, limit in claims:
        if distance > limit or index in used or joint in filled:
            continue
        points[joint] = point
        stale.discard(joint)
        measured.add(joint)
        filled.add(joint)
        used.add(index)
        if aim is not None:
            aims[joint] = aim
    return points, frozenset(stale), frozenset(measured), aims


# How a drawn arm is built, and why it is built rather than copied.
#
# The body tracker reports an elbow it solved from the shoulder, and on a folded
# arm that solution is simply wrong. On the 2026-11-28 16:36 P1 recording with
# both palms at the chest it put the elbow 25 px from the wrist, straight down
# from the shoulder, so the drawn arm was a stub inside the ribcage. On the
# 2026-11-29 recording the same failure put the elbow and the wrist together at
# the hip while the hands were on the belly: an arm drawn as one straight line
# down the side of the body, with the measured hand floating in front of it,
# attached to nothing.
#
# Three repairs have been tried. Holding the last good elbow flickers, because a
# hold that has to start, end, or be released when the hand travels is a joint
# that jumps. Solving two circles at the learned bone lengths cannot work here
# either: a forearm turned towards the lens projects to half its length - 56 px
# against a 122 px upper arm on the 11-29 recording - so the circles either do
# not meet or meet out in the room, which is the elbow 160 px from the shoulder
# in the doorway on 11-28 18:44.
#
# The upper arm is the joint that can be placed. It hangs, it does not
# foreshorten much, and it is a fixed fraction of the torso on everybody. So the
# elbow goes on the upper arm, and the forearm is the line from there to the
# measured wrist - the wrist being the joint the palm tracker measures to a few
# pixels, and its length being whatever the pose makes it rather than a number
# that has to be believed.
#
# Where the body tracker's own elbow is usable - a hanging arm, a T-pose - it is
# blended in by how closely it agrees with the placed one, so the two answers
# never switch: a blend slides between them, a switch jumps, and a jump at 30 fps
# is the flicker this class exists to stop. Because agreement is measured where
# the two elbows are, and not over time, an arm that starts moving is answered in
# the frame it moves in - which is what a filter could not do.
ARM_FIT = (0.40, 2.40)  # forearm / upper arm, for a body elbow worth believing
ARM_MIN_PX = 12.0  # shorter than this is not a bone, it is one joint landing on another
# Shoulder-to-elbow over shoulder-to-hip, measured on an adult. The elbow sits
# at the same fraction of the torso whatever the person's build, and both
# lengths shrink together when they turn away from the lens, so the ratio holds
# where the pixels do not.
#
# 0.45 and not the 0.56 an anatomy chart gives: the fraction is of the neck-to-
# hip span this sensor reports, and the hip joints sit above the real hip. On
# 564 arm samples from the P1 recording the body tracker's own elbow sits at a
# median of 0.86 of 0.52 - i.e. 0.447 - and the 11-29 still frames agree to
# within 3 px on a 273 px torso.
UPPER_OF_TORSO = 0.45
FORE_OF_UPPER = 0.78  # only used to judge how extended the arm is
# The upper arm is drawn hanging, tilted this far out from vertical. It swings
# towards the wrist as the arm extends, which is what makes the same rule a
# T-pose, a raised hand and a hand on the belly without a case for any of them.
ARM_OUT = 0.10
ARM_STRETCH = (0.45, 0.85)  # shoulder-wrist span over arm length: hanging .. reaching
# The body's elbow is believed only when two separate things agree: that it is
# on the upper arm this body has, and that it is on this arm at all. Two tests,
# because the two ways the body model fails need one each - a collapsed elbow is
# the right direction at the wrong length, a T-pose arm on a folded body is the
# right length in the wrong direction. Neither test alone catches both, and the
# drawn answer is only as good as the weaker one.
#
# The length test: how far the reported elbow is from the shoulder, over the
# upper arm this torso says it should be.
ARM_TRUST_TOLERANCE = 0.35
# The position test: how far the reported elbow is from the one this arm must
# have, in upper arms. Measured where the elbows are rather than over time, so
# an arm that starts moving is answered in the frame it moves in - the sixth of
# a second a time filter used to take is exactly the lag a fast swing showed.
ELBOW_AGREE = 0.55  # disagreement, in upper arms, at which the body is refused
# How fast that belief may change, in seconds. Letting go is immediate - the
# frames where the body's elbow is wrong are exactly the frames where the arm is
# moving - while taking it back is slow, because it is only taken back when the
# two answers already agree, so easing in cannot be seen.
TRUST_FALL = 0.03
TRUST_RISE = 0.14
# A solved arm survives the palm tracker losing the hand for this long, and it
# keeps travelling while it does. Standing still is what "the arm stops when I
# swing fast" was: motion blur and the hand's own speed take it away for a third
# of a second exactly when it is moving, and an arm frozen at the last
# measurement is 300 px behind by the time the hand comes back.
SOLVE_HOLD = 0.30
# How far that guess may run past the last measurement, in upper arms.
COAST_CAP = 1.1
# How much of the last speed is carried, in seconds of travel. The guess stops
# growing there: the longer the hand is unobserved, the less a straight line
# through its last step says about where it went, and a swing turned round
# during the gap would otherwise run the arm out into the room.
COAST_TIME = 0.12
# How fast a hand has to have been going to be carried on at all, in upper arms
# per second. A hand at rest is a hand whose landmark noise must not become
# motion; a hand being swung is 4 to 6 of these. Scale-free on purpose: the same
# swing is half as many pixels a second at twice the distance.
COAST_SPEED = (1.5, 3.5)
# The guess is aimed by the last measured step alone, not by a smoothed
# velocity: a swing reverses inside two frames, and an average of the two aims it
# at where the hand used to be going. A single noisy landmark misaims it by a few
# tens of pixels over a coast this short, which is the smaller error.
# A body wrist further than this from the palm's last one is the body model
# talking, not a measurement: the hand moved, or the sensor lost it and put the
# wrist by the hip.
PALM_TRUST = 80.0
# Filter time constants for the drawn joints, in seconds, chosen by how fast the
# joint is moving. A joint that is hardly moving is answering landmark noise, and
# 75 ms of smoothing is what stops the outline crawling. A joint that is moving is
# the player, and every millisecond of smoothing is the arm trailing the hand, so
# it gets almost none. On the 11-29 10:10 recording the camera delivers 16 fps -
# the bus, not the processor - which already averages 60 ms of a swing, so a fixed
# 45 ms filter on top of that was a third of a frame of lag on a hand that was
# moving 37 px a frame. The two blend by speed rather than switching, so a hand
# that starts or stops does not step.
SMOOTH_SLOW = 0.075
SMOOTH_FAST = 0.012
SMOOTH_SPEED = (60.0, 300.0)  # px/s, between "standing still" and "swinging"
# A joint further than this in one frame was not tracked continuously but
# re-acquired, and filtering across it would drag the arm through the torso.
SMOOTH_JUMP = 110.0

ARMS = ((2, 3, 16, 4), (5, 6, 17, 7))  # shoulder, elbow, wrist, hand


def _distance(a, b) -> float:
    return math.hypot(a[0] - b[0], a[1] - b[1])


def _fits(upper: float, fore: float) -> bool:
    """Could these two segments be one arm, as drawn?"""
    return upper > ARM_MIN_PX and ARM_FIT[0] * upper <= fore <= ARM_FIT[1] * upper


def _clamp(value: float, low: float, high: float) -> float:
    return low if value < low else high if value > high else value


def _torso_hip(points):
    """The hip midpoint, from whichever pair of joints is reported."""
    left, right = points.get(10), points.get(13)
    if left is not None and right is not None:
        return ((left[0] + right[0]) * 0.5, (left[1] + right[1]) * 0.5)
    return points.get(9) or points.get(8)


def _upper_arm(points, shoulder):
    """Shoulder-to-elbow in pixels, from the torso this frame draws.

    The torso is the ruler because it is the one length in the picture that is
    both big and nearly parallel to the lens: it barely foreshortens, and the
    upper arm is a fixed fraction of it. A person who walks closer gets a longer
    torso and a longer arm in the same frame, so the fraction keeps working
    where a stored pixel count would not.
    """
    hip = _torso_hip(points)
    if hip is None:
        return None
    top = points.get(1) or shoulder
    torso = _distance(top, hip)
    if torso < ARM_MIN_PX:
        return None
    return UPPER_OF_TORSO * torso


def _elbow_hang(shoulder, wrist, upper, centre_x):
    """The elbow, on the upper arm, hanging - or swung towards a reached wrist."""
    sx, sy = float(shoulder[0]), float(shoulder[1])
    wx, wy = float(wrist[0]), float(wrist[1])
    side = -1.0 if centre_x is not None and sx < centre_x else 1.0
    hang = math.hypot(ARM_OUT * side, 1.0)
    hx, hy = ARM_OUT * side / hang, 1.0 / hang
    span = math.hypot(wx - sx, wy - sy)
    arm = upper * (1.0 + FORE_OF_UPPER)
    stretch = 0.0
    if arm > 1e-6:
        stretch = _clamp(
            (span / arm - ARM_STRETCH[0]) / (ARM_STRETCH[1] - ARM_STRETCH[0]), 0.0, 1.0
        )
    if span > 1e-6:
        # Fully extended, the upper arm lines up with the shoulder-wrist line -
        # which is what a T-pose is. Hanging, it does not, and every angle
        # between the two is a real pose.
        #
        # Rotated, not interpolated: lifting a hand from the belly to overhead
        # swings the target through more than a hundred degrees, and lerping the
        # components through that turns the drawn upper arm thirty degrees in
        # one frame - a jump, at the exact moment the elbow should be calm.
        tx, ty = (wx - sx) / span, (wy - sy) / span
        base = math.atan2(hy, hx)
        turn = math.atan2(ty, tx) - base
        turn = (turn + math.pi) % (2.0 * math.pi) - math.pi
        # A shoulder cannot swing through the ribcage. Taking the short way
        # round from hanging to a hand overhead passes through straight down and
        # out the other side, which draws the upper arm across the body. Go the
        # way a shoulder actually goes - out to the side first, then up.
        if abs(turn) > math.pi / 2.0:
            if side < 0.0 and turn < 0.0:
                turn += 2.0 * math.pi
            elif side > 0.0 and turn > 0.0:
                turn -= 2.0 * math.pi
        angle = base + stretch * turn
        hx, hy = math.cos(angle), math.sin(angle)
    return (sx + upper * hx, sy + upper * hy)


def _elbow_trust(shoulder, placed, elbow, wrist, upper) -> float:
    """How much of the body tracker's elbow to keep, from where and how big it is.

    Two questions, and the answer is the smaller of the two. Is this elbow on
    the upper arm this body has - the length test, which catches the collapsed
    elbow by the hip and the one solved out past the body? And is it on this arm
    at all - the position test, which catches an elbow of the right length
    pointing the wrong way, i.e. the T-pose arm the model draws on a folded
    body. Both have to agree before the body's answer is used.
    """
    span = _distance(shoulder, elbow)
    if span < 1e-6 or upper is None or upper <= 1e-6:
        return 0.0
    if wrist is not None and not _fits(span, _distance(elbow, wrist)):
        return 0.0
    length = 1.0 - _clamp(abs(span / upper - 1.0) / ARM_TRUST_TOLERANCE, 0.0, 1.0)
    place = 1.0 - _clamp(_distance(placed, elbow) / (ELBOW_AGREE * upper), 0.0, 1.0)
    return min(length, place)


class ArmSolver:
    """Places each elbow on its upper arm and blends in the body's own when sane.

    Nothing here holds a joint still: a joint that stops and starts again is a
    joint that jumps, and a jump at 30 fps is the flicker this class exists to
    stop. What is held is a *direction of travel* - the wrist of a hand the palm
    tracker has lost carries on at the speed it was measured at - and the only
    other state is a filter on the output. Both move the arm rather than snapping
    it.
    """

    def __init__(self) -> None:
        self._solved: dict[int, tuple[tuple[float, float], float]] = {}
        self._palm_wrist: dict[int, tuple[tuple[float, float], float]] = {}
        self._palm_vel: dict[int, tuple[float, float]] = {}
        self._trust: dict[int, float] = {}
        self._drawn: dict[int, tuple[float, float]] = {}
        self._arm_lengths: dict[int, tuple[float, float]] = {}
        self._stamp: float | None = None
        # Elbows this frame that the body tracker got wrong, so the preview can
        # say so: a picture that silently corrects the sensor is harder to trust
        # than one that admits which joints it placed.
        self.placed: set[int] = set()

    def reset(self) -> None:
        self._solved.clear()
        self._palm_wrist.clear()
        self._palm_vel.clear()
        self._trust.clear()
        self._drawn.clear()
        self._arm_lengths.clear()
        self._stamp = None

    def forward_reaches(self, body, hands, swapped: bool = False):
        result = {}
        if body is None or not body.body_id or not body.is_fresh():
            return result
        surfaces = {
            hand["side"]: hand["wrist"]
            for hand in hands
            if hand.get("wristDepthMeasured")
            and not hand.get("held")
            and hand.get("wrist")
            and hand.get("wristBodySession") == body.session
            and hand.get("wristBodyId") == body.body_id
        }
        for side, (s, e, w, _) in zip(("Left", "Right"), ARMS, strict=True):
            shoulder = body.joint(s, min_status=2)
            elbow = body.joint(e, min_status=2)
            wrist = body.joint(w, min_status=2)
            if shoulder is None or not 200 < shoulder[2] < 8000:
                continue
            if elbow is not None:
                if wrist is not None:
                    a, b = math.dist(shoulder, elbow), math.dist(elbow, wrist)
                    if 100 < a < 580 and 100 < b < 550:
                        self._arm_lengths[w] = (a, b)
                continue
            anat_side = ("Right" if side == "Left" else "Left") if swapped else side
            wrist = wrist if wrist is not None else surfaces.get(anat_side)
            if wrist is None or not 200 < wrist[2] < 8000:
                continue
            a, b = self._arm_lengths.get(w, (280.0, 280.0))
            reach = math.dist(shoulder, wrist)
            depth = shoulder[2] - wrist[2]
            if not (
                0.85 * (a + b) <= reach <= 1.3 * (a + b)
                and depth >= 0.75 * reach
                and abs(wrist[1] - shoulder[1]) <= 0.35 * reach
            ):
                continue
            inferred = body.joint(e)
            if inferred is not None and abs(math.dist(inferred, wrist) - b) <= 0.2 * b:
                continue
            weight = a * wrist[2] / (b * shoulder[2] + a * wrist[2])
            result[w] = (weight, depth)
        return result

    def solve(
        self,
        points,
        measured,
        aims=None,
        centre_x=None,
        now=None,
        forward_reaches=None,
    ):
        """Return the pixels to draw, and which of them are old rather than new.

        ``measured`` names the wrists the palm tracker measured this frame, so a
        wrist it lost is not mistaken for one it reported. ``aims`` maps a wrist
        to ``(dx, dy, palm)`` - knuckle-to-wrist, and the palm's length in
        pixels - which is what puts the hand joint in the palm instead of at the
        body model's default pose by the hip.
        """
        if not points:
            return {}, frozenset()
        aims = aims or {}
        forward_reaches = forward_reaches or {}
        now = time.perf_counter() if now is None else float(now)
        dt = 0.0 if self._stamp is None else max(0.0, now - self._stamp)
        self._stamp = now
        out = dict(points)
        held: set[int] = set()
        self.placed = set()
        for shoulder_id, elbow_id, wrist_id, hand_id in ARMS:
            shoulder = out.get(shoulder_id)
            if shoulder is None:
                continue
            elbow_raw = out.get(elbow_id)
            wrist = out.get(wrist_id)
            aim = aims.get(wrist_id)
            upper = _upper_arm(points, shoulder)
            if wrist_id in measured and wrist is not None:
                last = self._palm_wrist.get(wrist_id)
                if last is not None:
                    gap = now - last[1]
                    if gap > 1e-9:
                        # Velocity over the gap since the last measurement, not
                        # since the last frame: a hand re-acquired after three
                        # dropped frames has moved for all three.
                        self._palm_vel[wrist_id] = (
                            (wrist[0] - last[0][0]) / gap,
                            (wrist[1] - last[0][1]) / gap,
                        )
                self._palm_wrist[wrist_id] = (wrist, now)
            elif wrist is not None and wrist_id not in forward_reaches:
                # The palm tracker lost this hand. Its wrist carried on at the
                # speed it was measured at is the best guess for where the hand
                # went - and the body model's wrist is compared against that
                # guess rather than against the last measurement, or a hand that
                # has been gone for three frames looks like it agrees with a
                # body model that never moved.
                kept = self._palm_wrist.get(wrist_id)
                if kept is not None and now - kept[1] <= SOLVE_HOLD:
                    guess = self._coast(wrist_id, kept, now, upper)
                    if _distance(wrist, guess) > PALM_TRUST:
                        wrist = guess
                        out[wrist_id] = wrist
                        aim = None
            elbow = elbow_raw
            if wrist is not None and wrist_id in forward_reaches:
                weight, _ = forward_reaches[wrist_id]
                elbow = (
                    shoulder[0] + weight * (wrist[0] - shoulder[0]),
                    shoulder[1] + weight * (wrist[1] - shoulder[1]),
                )
                self._solved[elbow_id] = (elbow, now)
                self.placed.add(elbow_id)
                held.add(elbow_id)
            elif upper is not None and wrist is not None:
                placed = _elbow_hang(shoulder, wrist, upper, centre_x)
                if elbow_raw is None:
                    elbow = placed
                else:
                    trust = _elbow_trust(shoulder, placed, elbow_raw, wrist, upper)
                    # Smoothed in time as well as in space: a flickering trust
                    # blends two different elbows at a flickering weight, which
                    # shakes the drawn joint even when neither elbow moves.
                    # Falling and rising are not symmetric - see TRUST_FALL.
                    if dt > 1e-9:
                        was = self._trust.get(elbow_id, trust)
                        tau = TRUST_RISE if trust > was else TRUST_FALL
                        trust = was + (1.0 - math.exp(-dt / tau)) * (trust - was)
                    self._trust[elbow_id] = trust
                    if trust <= 0.02:
                        elbow = placed
                        self.placed.add(elbow_id)
                    elif trust >= 0.98:
                        elbow = elbow_raw
                    else:
                        elbow = (
                            placed[0] + trust * (elbow_raw[0] - placed[0]),
                            placed[1] + trust * (elbow_raw[1] - placed[1]),
                        )
                self._solved[elbow_id] = (elbow, now)
            elif elbow is None:
                kept = self._solved.get(elbow_id)
                if kept is not None and now - kept[1] <= SOLVE_HOLD:
                    # No torso to measure against and no body elbow: hold the
                    # last one across the gap rather than drop the arm.
                    elbow = kept[0]
                    held.add(elbow_id)
            if elbow is not None:
                out[elbow_id] = elbow
            wrist = out.get(wrist_id)
            hand = out.get(hand_id)
            if aim is not None and wrist is not None:
                # The hand joint is the palm's centre: part of a measured palm
                # back from the wrist along the knuckle line. Left where the
                # body model puts it by default, it read as a second arm.
                palm = aim[2]
                hand = (wrist[0] - 0.45 * palm * aim[0], wrist[1] - 0.45 * palm * aim[1])
                out[hand_id] = hand
            elif hand is not None and wrist is not None and elbow is not None:
                if _distance(hand, wrist) > max(60.0, 1.6 * _distance(elbow, wrist)):
                    del out[hand_id]
                    hand = None
            for joint in (shoulder_id, elbow_id, wrist_id, hand_id):
                point = out.get(joint)
                if point is None:
                    continue
                out[joint] = self._filter(joint, point, dt)
        return out, frozenset(held)

    def _coast(self, wrist_id: int, kept, now: float, upper):
        """The last measured wrist, carried on the way it was travelling."""
        age = now - kept[1]
        vx, vy = self._palm_vel.get(wrist_id, (0.0, 0.0))
        if upper is None or upper <= 1e-6 or age <= 1e-9:
            return kept[0]
        speed = math.hypot(vx, vy)
        low, high = COAST_SPEED
        # A hand that was barely moving was not travelling anywhere: what its
        # landmarks did was noise, and carrying noise on is drift.
        moving = _clamp((speed / upper - low) / (high - low), 0.0, 1.0)
        travel = speed * COAST_TIME * (1.0 - math.exp(-age / COAST_TIME))
        travel = min(travel, COAST_CAP * upper) * moving
        if travel <= 1e-9 or speed <= 1e-9:
            return kept[0]
        unit = travel / speed
        return (kept[0][0] + vx * unit, kept[0][1] + vy * unit)

    def _filter(self, joint: int, point, dt: float):
        """One pole, with the gain set by elapsed time so it reads the same at any fps."""
        previous = self._drawn.get(joint)
        if previous is None or dt <= 1e-9:
            self._drawn[joint] = point
            return point
        travel = _distance(point, previous)
        if travel > SMOOTH_JUMP:
            # A jump this big is a re-acquisition, not motion: following it at
            # filter speed would drag the drawn arm through the torso.
            self._drawn[joint] = point
            return point
        low, high = SMOOTH_SPEED
        speed = travel / dt
        mix = _clamp((speed - low) / (high - low), 0.0, 1.0)
        tau = SMOOTH_SLOW + (SMOOTH_FAST - SMOOTH_SLOW) * mix
        gain = 1.0 - math.exp(-dt / tau)
        filtered = (
            previous[0] + gain * (point[0] - previous[0]),
            previous[1] + gain * (point[1] - previous[1]),
        )
        self._drawn[joint] = filtered
        return filtered


def main() -> int:
    args = parse_args()
    bridge = start_bridge(args) if args.start_bridge else None
    feed = None
    body = None
    wrist_depth = None
    tracker = None
    pose_tracker = None
    hand_worker = None
    preview = None
    trace = None
    joints_trace = None
    hands_trace = None
    try:
        feed = connect_uvc(args) if uses_uvc(args) else connect_feed(args.color_port)
        tracker = HandTracker(mirror_sides=args.mirror)
        if args.pose_every > 0:
            pose_tracker = body_orientation.BodyOrientationTracker(
                model_path=args.pose_model, pose_every=args.pose_every
            )
            if pose_tracker.available:
                hand_worker = ThreadPoolExecutor(max_workers=1, thread_name_prefix="hand-inference")
                print(f"360° 身体正反面与朝向追踪已启用（每 {args.pose_every} 帧更新）。")
            else:
                pose_tracker = None
        lift = hand3d.HandLift()
        if args.body_port > 0:
            try:
                body = BodyFeed(port=args.body_port)
            except OSError as error:
                print(
                    f"无法监听身体骨架 127.0.0.1:{args.body_port}（{error}），"
                    "左右手改用 MediaPipe 标签。"
                )
        if args.wrist_depth_port and isinstance(feed, UvcFeed) and body is not None:
            from wrist_depth import WristDepthFeed, pose_rays

            try:
                wrist_depth = WristDepthFeed(args.wrist_depth_port)
            except OSError as error:
                print(f"手腕深度通道未启动（{error}），沿用身体关节深度。")

        sink = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
        session = f"{Path(sys.executable).stat().st_size}-{int(time.time() * 1000)}"
        left_smoother = curl_module.CurlSmoother()
        right_smoother = curl_module.CurlSmoother()
        previous = time.perf_counter()
        sequence = 0
        counted = 0
        started = previous
        first_index = None
        last_send = 0.0
        paired = False
        missing = {"Left": None, "Right": None}
        held: dict[str, tuple[dict, float]] = {}
        # Every joint the bridge reports is drawn; the ones it has no report
        # for at all are held where they were last seen, briefly, so a sensor
        # that drops one joint for a frame does not make the arm blink. The
        # bridge has already replaced an implausible guess with the last
        # tracked point, so a low-confidence joint is a bounded answer, not a
        # ticket to fly across the room.
        joints_kept = overlay.JointTrack()
        recovery = BodyRecovery()
        showing_recovery = False
        arms = ArmSolver()
        # Tracing is off by default: it writes a row per body per frame, which
        # is only worth doing while "the skeleton is beside the player" is an
        # open question.
        if args.trace:
            trace = open(args.trace, "w", encoding="utf-8", newline="")
            trace.write(
                "t,people,selected,id,status,joints,mean_x,mean_z,"
                "torso_x,torso_y,torso_z,u,v,pred_u,pred_v\n"
            )
            print(f"人体坐标逐步写入 {args.trace}")
        if args.trace_joints:
            joints_trace = open(args.trace_joints, "w", encoding="utf-8", newline="")
            joints_trace.write("t,id,type,status,u,v,du,dv,x,y,z\n")
            print(f"关节坐标逐步写入 {args.trace_joints}")
        if args.trace_hands:
            hands_trace = open(args.trace_hands, "w", encoding="utf-8", newline="")
            hands_trace.write(
                "t,side,score,grip,curl,resent,x0,x1,x2,y0,y1,y2,z0,z1,z2,wx,wy,wz,body_wrist\n"
            )
            print(f"手部坐标逐步写入 {args.trace_hands}")

        if args.preview:
            import cv2

            # Two rigs run side by side, so the titles have to differ: OpenCV
            # treats an identical name as the same window and the second
            # instance would draw over the first one's picture.
            title = f"DollFight {args.label} camera + body skeleton" if args.label else None
            # Name the UVC index: both Astra cameras are called "USB Camera",
            # so this is the only way to tell which window is which camera.
            if title and isinstance(feed, UvcFeed):
                title = f"DollFight {args.label} UVC {feed.index} + body skeleton"
            preview = PreviewWindow(cv2, name=title) if title else PreviewWindow(cv2)

        prefix = f"[{args.label}] " if args.label else ""
        print(f"{prefix}手部追踪已启动 -> {args.host}:{args.hand_port}，Ctrl+C 退出。")
        droughts = 0
        while True:
            try:
                _width, _height, _index, _stamp, image = feed.read_latest()
                droughts = 0
            except ColorFeedError as error:
                # UvcFeed reopens the capture by itself; give it three rounds
                # before calling the camera dead. Closing the window on the
                # first blink is what made "没有预览窗口" impossible to diagnose.
                droughts += 1
                if droughts >= 3:
                    raise
                print(f"{prefix}画面中断，正在重连摄像头（{droughts}/3）：{error}")
                continue
            if first_index is None:
                first_index = _index
                # One frame from this camera, on disk, next to the depth frame
                # the bridge writes. Two pictures of the same room is the only
                # honest way to answer "is the skeleton drawn in this camera's
                # pixels" - and it costs a single file per run.
                if preview is not None:
                    name = f"astra-color-{args.label or 'cam'}.png"
                    preview.cv2.imwrite(name, image[:, :, ::-1])
                    print(f"{prefix}首帧彩色已存为 {name}")
            if _height:
                lift.aspect = float(_width) / float(_height)
            now = time.perf_counter()
            delta = max(1e-3, now - previous)
            previous = now
            video_stamp = int((now - started) * 1000)
            # Both models read the same immutable exposure. Join before fusion, so
            # a slow hand frame never queues or gets paired with a later body.
            hand_job = (
                hand_worker.submit(tracker.process, image, video_stamp) if hand_worker else None
            )

            depth_frame = None
            if body is not None:
                body.poll()
                if wrist_depth is not None:
                    depth_frame = wrist_depth.nearest(_stamp, body.session, body.body_id)
                if body.switched:
                    # A new person is a new skeleton: pixels held from the last
                    # one would draw a second arm next to the first. Keep
                    # pose_tracker running because Astra often assigns a new
                    # body_id to the same player mid-spin through 90 degrees.
                    joints_kept.reset()
                    arms.reset()
                    print(f"{prefix}骨架跟随的人体已切换为 id={body.body_id}")
            scene_coverage = depth_frame.range_coverage() if depth_frame is not None else None
            # What the sensor reported this frame, and what it stands behind.
            # Both are cheap, and both the preview and the console line want
            # them: the gap between the two numbers is the sensor losing limbs.
            body_screens = body.screens() if body is not None else {}
            sure_screens = body.screens(min_status=2) if body is not None else {}
            # This is a display-only correction in the SDK's pixel grid. It
            # must not change the 3-D skeleton sent to the Unity character.
            live_screens = {
                kind: (
                    point[0] * args.preview_scale_x + args.preview_offset_x,
                    point[1] * args.preview_scale_y + args.preview_offset_y,
                )
                for kind, point in body_screens.items()
            }
            if trace is not None and body is not None:
                for row in body.summary():
                    torso = row.get("torso") or {}
                    z = torso.get("z") or 0.0
                    pred_u = 320.0 + torso.get("x", 0.0) * FOCAL_X / z if z > 1.0 else 0.0
                    pred_v = 240.0 - torso.get("y", 0.0) * FOCAL_Y / z if z > 1.0 else 0.0
                    u, v = torso.get("u"), torso.get("v")
                    trace.write(
                        f"{now - started:.3f},"
                        f"{body.tracked_count},{body.body_id},{row['id']},{row['status']},"
                        f"{row['joints']},{row['mean_x']:.1f},{row['mean_z']:.1f},"
                        f"{torso.get('x', 0.0):.1f},{torso.get('y', 0.0):.1f},{z:.1f},"
                        f"{'' if u is None else format(u, '.1f')},"
                        f"{'' if v is None else format(v, '.1f')},"
                        f"{pred_u:.1f},{pred_v:.1f}\n"
                    )
                trace.flush()
            if joints_trace is not None and body is not None:
                for joint in body.joint_rows():
                    joints_trace.write(
                        f"{now - started:.3f},{joint['id']},{joint['type']},{joint['status']},"
                        f"{'' if joint['u'] is None else format(joint['u'], '.1f')},"
                        f"{'' if joint['v'] is None else format(joint['v'], '.1f')},"
                        f"{'' if joint['du'] is None else format(joint['du'], '.1f')},"
                        f"{'' if joint['dv'] is None else format(joint['dv'], '.1f')},"
                        f"{joint['x']:.1f},{joint['y']:.1f},{joint['z']:.1f}\n"
                    )
                joints_trace.flush()
            orientation = None
            orientation_fresh = False
            if pose_tracker is not None:
                torso_uv = None
                if body is not None and live_screens and usable_native_torso(body.body):
                    grid_w, grid_h = body.screen_size()
                    anchor_px = live_screens.get(1) or live_screens.get(8) or live_screens.get(9)
                    if anchor_px is not None and grid_w > 0 and grid_h > 0:
                        torso_uv = (
                            min(1.0, max(0.0, anchor_px[0] / grid_w)),
                            min(1.0, max(0.0, anchor_px[1] / grid_h)),
                        )
                orientation, orientation_fresh = pose_tracker.update(
                    image,
                    now,
                    int((now - started) * 1000),
                    body_torso_uv=torso_uv,
                    recovery_torso=recovery.reference_torso(_stamp),
                )
            astra_swapped = body_orientation.is_astra_side_swapped(body, orientation)
            recovered = None
            recovered_view = None
            if uses_uvc(args) and _width * 3 == _height * 4 and body is not None:
                calibration = None
                if wrist_depth is not None and wrist_depth.calibration_key is not None:
                    if wrist_depth.calibration_key[0] == body.session:
                        calibration = wrist_depth.calibration
                recovered = recovery.update(
                    body, orientation, orientation_fresh, depth_frame, calibration, _stamp
                )
                recovered_view = recovery.preview(_stamp)
            if (recovered_view is not None) != showing_recovery:
                joints_kept.reset()
                arms.reset()
                showing_recovery = recovered_view is not None
            recovery_tag = ""
            display_body_id = body.body_id if body else 0
            if recovered_view is not None:
                recovered_frame, live_screens = recovered_view
                recovered_user = recovered_frame["bodies"][0]
                display_body_id = recovered_user["id"]
                body_screens = live_screens
                sure_screens = {
                    joint["type"]: live_screens[joint["type"]]
                    for joint in recovered_user["joints"]
                    if joint["status"] == 2
                }
                recovery_tag = (
                    " RGB+depth" if recovered_user["rootDepthMeasured"] else " RGB-relative"
                )
            rays = None
            if orientation_fresh and depth_frame is not None and _width * 3 == _height * 4:
                rays = pose_rays(depth_frame, body, orientation, astra_swapped, _stamp)

            detected = (
                hand_job.result() if hand_job is not None else tracker.process(image, video_stamp)
            )
            pose_paired = body_orientation.pair_hands_with_pose(detected, orientation)
            body_paired = not pose_paired and assign_sides(detected, body, swapped=astra_swapped)
            if body_paired and not paired:
                paired = True
                print("左右手已按身体骨架的手腕位置配对，不再依赖 MediaPipe 标签。")
            # No-op whenever the lines above gave the two hands different sides.
            split_shared_sides(
                detected,
                mirrored_back_facing=(
                    bool(orientation.back_facing) if orientation is not None else False
                ),
            )

            entries = []
            seen = set()
            for hand in detected:
                if hand["score"] < args.min_confidence:
                    continue
                side = hand["side"]
                solved = lift.solve(hand["screen"], side, basis=palm_frame(hand))
                if solved is None:
                    continue
                points, _palm_pixels, axes = solved
                palm_mm = palm_millimetres(hand)
                if not skeleton.is_plausible(points, palm_mm):
                    continue
                seen.add(side)
                smoother = left_smoother if side == "Left" else right_smoother
                curls = smoother.apply(curl_module.compute_curls(hand["points"]), delta)
                gesture = curl_module.classify(curls)
                surface = None
                astra_side = ("Right" if side == "Left" else "Left") if astra_swapped else side
                if depth_frame is not None and abs(time.perf_counter() * 1000 - _stamp) <= 160:
                    joint = 16 if astra_side == "Left" else 17
                    surface = wrist_depth.measure(
                        depth_frame, hand, astra_side, body, body_joint_status(body, joint), _stamp
                    )
                entry = protocol.hand_entry(
                    side,
                    hand["score"],
                    points,
                    palm_mm,
                    curls,
                    gesture,
                    basis=wire_axes(axes),
                    wrist=surface
                    if surface is not None
                    else wrist_millimetres(
                        hand,
                        body,
                        side,
                        swapped=astra_swapped,
                        calibration=depth_frame.calibration if depth_frame is not None else None,
                    ),
                )
                if surface is not None and "wrist" in entry:
                    entry.update(
                        wristDepthMeasured=True,
                        wristBodyId=body.body_id,
                        wristBodySession=body.session,
                    )
                entries.append(entry)
                held[side] = (entry, now)
                trace_hand(
                    hands_trace,
                    now,
                    side,
                    entry,
                    hand["score"],
                    lift.grip(side),
                    0,
                    body,
                    swapped=astra_swapped,
                )
            # A refused frame used to drop that hand out of the packet, and the
            # receiver answers a missing hand by easing it back towards its bind
            # pose. Curling four fingers into a thumbs-up is enough to produce
            # those frames - MediaPipe's landmarks fold through each other and
            # the palm measures wider than it is long - so at 24 fps the wrist
            # spent whole seconds flapping between the tracked pose and the bind
            # pose, which is the "arm will not stay under control" report.
            # Rendering can hold this pose. Combat needs its original expiry:
            # each retransmission must not restart the hand-loss grace period.
            for side, (entry, stamp) in held.items():
                if side not in seen and now - stamp <= HAND_HOLD:
                    entries.append({**entry, "held": True})
                    # Marked, because a re-sent pose is the one frame where the
                    # packet and the picture disagree on purpose.
                    trace_hand(
                        hands_trace,
                        now,
                        side,
                        entry,
                        entry.get("confidence", 0.0),
                        lift.grip(side),
                        1,
                        body,
                        swapped=astra_swapped,
                    )
            for side in ("Left", "Right"):
                if side in seen:
                    missing[side] = None
                elif missing[side] is None:
                    missing[side] = now
                elif now - missing[side] > HAND_GRACE:
                    (left_smoother if side == "Left" else right_smoother).reset()
                    lift.reset(side)

            # Keep a steady heartbeat and stream fresh 360-degree orientation
            # even when both hands are hidden behind the player's back.
            if entries or orientation_fresh or now - last_send > 0.2:
                sink.sendto(
                    protocol.encode(
                        session,
                        sequence,
                        int(now * 1000),
                        entries,
                        orientation=orientation,
                        pose_rays=rays,
                        recovered_body=recovered,
                        capture_host_ms=_stamp if isinstance(feed, UvcFeed) else None,
                        processing_ms=(time.perf_counter() - now) * 1000,
                    ),
                    (args.host, args.hand_port),
                )
                last_send = now
            sequence += 1
            counted += 1

            if preview is not None:
                frame = image[:, :, ::-1].copy()
                # Colour runs at 320x240 so two cameras fit on one USB bus; the
                # joints are projected into the SDK's 640x480 depth grid. Scale
                # the picture up to that grid rather than scaling every joint
                # down, so the drawing code stays bit-for-bit what the
                # single-camera build used.
                if body is not None:
                    grid = body.screen_size()
                    if frame.shape[1] != grid[0] or frame.shape[0] != grid[1]:
                        frame = preview.cv2.resize(
                            frame, (grid[0], grid[1]), interpolation=preview.cv2.INTER_LINEAR
                        )
                # Body first: the hand dots have to stay legible on top of it.
                # Joints with no report at all keep their last pixel for a
                # moment - see overlay.JointTrack.
                drawn_points = joints_kept.update(live_screens)
                # A wrist is drawn where the palm tracker sees the hand, which
                # is a measurement, instead of where the body tracker guessed
                # it from the shoulder. That runs even when nothing is stale: a
                # wrist the sensor never saw at all (T-pose from the first
                # frame) is missing rather than held, so gating on `stale` is
                # what left those arms undrawn.
                if detected:
                    drawn_points, held_joints, measured, palm_aims = wrists_from_palms(
                        drawn_points, joints_kept.stale, detected, frame.shape[1], frame.shape[0]
                    )
                else:
                    held_joints, measured, palm_aims = joints_kept.stale, frozenset(), {}
                # The elbow is solved from the shoulder, the measured wrist and
                # the palm's aim - see ArmSolver. It also drops a hand joint the
                # body model left at its default pose by the hip, which used to
                # draw a second arm from the wrist down to the hip.
                neck = drawn_points.get(1)
                if neck is None:
                    # The chest joint is the first one a turned-away body loses;
                    # the shoulder line is on the same height, so it can stand in
                    # for the midline the arm's side is read from.
                    left_shoulder, right_shoulder = drawn_points.get(2), drawn_points.get(5)
                    if left_shoulder is not None and right_shoulder is not None:
                        neck = (
                            (left_shoulder[0] + right_shoulder[0]) * 0.5,
                            (left_shoulder[1] + right_shoulder[1]) * 0.5,
                        )
                forward_reaches = arms.forward_reaches(body, entries, swapped=astra_swapped)
                drawn_points, arm_solved = arms.solve(
                    drawn_points,
                    measured,
                    aims=palm_aims,
                    centre_x=None if neck is None else neck[0],
                    now=now,
                    forward_reaches=forward_reaches,
                )
                held_joints = frozenset(held_joints) | arm_solved
                if drawn_points:
                    overlay.draw(preview, frame, drawn_points, held_joints)
                for hand in detected:
                    if hand["screen"] is not None:
                        for x, y in hand["screen"]:
                            centre = (int(x * frame.shape[1]), int(y * frame.shape[0]))
                            preview.circle(frame, centre, 2, (0, 255, 0), -1)
                    if hand["screen"] is None:
                        continue
                    # Which side of the hand the picture is showing, decided by
                    # the same 2D landmarks that build the skeleton. Printed
                    # next to the hand so "the avatar shows the back of its hand
                    # while I am showing my palm" can be split into "the
                    # tracker lost the side" and "the avatar lost the side"
                    # without reading any numbers.
                    wrist = hand["screen"][skeleton.WRIST]
                    preview.putText(
                        frame,
                        f"{hand['side'][0]} {palm_facing(hand)}",
                        (int(wrist[0] * frame.shape[1]) - 20, int(wrist[1] * frame.shape[0]) + 18),
                        preview.FONT_HERSHEY_SIMPLEX,
                        0.6,
                        (0, 255, 255),
                        2,
                    )
                rate = counted / max(1e-3, now - started)
                facing_tag = (
                    f"  yaw={orientation.chest_yaw:+.0f}"
                    f"({'BACK' if orientation.back_facing else 'FRONT'})"
                    if orientation is not None
                    else ""
                )
                preview.putText(
                    frame,
                    f"{rate:.1f} fps{recovery_tag}  hands={len(entries)}  body={len(body_screens)}"
                    f" sure={len(sure_screens)}"
                    f"  id={display_body_id}"
                    f"  sdkPeople={body.tracked_count if body is not None else 0}"
                    f"  arm={len(arms.placed)}{facing_tag}",
                    (8, 24),
                    preview.FONT_HERSHEY_SIMPLEX,
                    0.65,
                    (0, 255, 255),
                    2,
                )
                if wrist_depth is not None:
                    depth_line = wrist_depth_line(entries, body, swapped=astra_swapped)
                    if not depth_line and scene_coverage is not None:
                        view, center = scene_coverage
                        depth_line = f"Depth returns   view {view:.1%}   center {center:.1%}"
                    if depth_line:
                        preview.putText(
                            frame,
                            depth_line,
                            (8, 46),
                            preview.FONT_HERSHEY_SIMPLEX,
                            0.55,
                            (255, 255, 255),
                            2,
                        )
                if forward_reaches:
                    reaches = "  ".join(
                        f"{'L' if w == 16 else 'R'} forward {dz / 10:.0f} cm"
                        for w, (_, dz) in forward_reaches.items()
                    )
                    preview.putText(
                        frame,
                        reaches + " (elbow estimated)",
                        (8, 68),
                        preview.FONT_HERSHEY_SIMPLEX,
                        0.55,
                        (255, 255, 255),
                        2,
                    )
                hint = None
                if body is None:
                    hint = "身体通道未启动：端口 " + str(args.body_port) + " 被占用"
                elif body.received == 0:
                    # Nothing at all on the port. That is not "nobody in shot":
                    # the bridge either failed to open the camera or died, and
                    # its own window holds the reason. Saying "step back" here
                    # sent the user walking backwards in front of a camera that
                    # was never streaming.
                    hint = (
                        "没收到身体数据：桥没在跑，看 Astra " + (args.label or "P1") + " 窗口的报错"
                    )
                elif wrist_depth is not None and wrist_depth.blank_depth(_stamp):
                    hint = "Depth: no range"
                    if recovered_view is not None:
                        hint += " | RGB tracking"
                    hint += " | Wall 1-2 m"
                elif not body_screens:
                    hint = "未检测到人体：请退后，让全身入镜"
                if hint is not None:
                    preview.putText(
                        frame,
                        hint,
                        (8, frame.shape[0] - 16),
                        preview.FONT_HERSHEY_SIMPLEX,
                        0.8,
                        (0, 0, 255),
                        2,
                    )
                # Keep the camera view compact after tracking and drawing at full resolution.
                if frame.shape[1] > 360:
                    height = round(frame.shape[0] * 360 / frame.shape[1])
                    frame = cv2.resize(frame, (360, height), interpolation=cv2.INTER_AREA)
                preview.show(frame)
                if preview.closed:
                    if preview.error is not None:
                        print(f"预览窗口已关闭：{preview.error}")
                    break

            if counted % 60 == 0:
                rate = counted / max(1e-3, now - started)
                # Two different numbers: how fast this loop is going, and how
                # fast the camera is actually producing frames. Reading the gap
                # tells a slow tracker apart from a slow camera, which the
                # processing rate alone cannot.
                elapsed = max(1e-3, now - started)
                camera = (_index - first_index) / elapsed if first_index is not None else 0.0
                depth_note = (
                    "  深度帧连续全零，请清空镜头前方并对准 1–2 米外的墙面"
                    if wrist_depth is not None and wrist_depth.blank_depth(_stamp)
                    else ""
                )
                if scene_coverage is not None:
                    view, center = scene_coverage
                    depth_note += f"  深度有效像素 全图 {view:.1%} / 中央 {center:.1%}"
                print(
                    f"{counted} 帧  {rate:.1f} fps  相机 {camera:.1f} fps  "
                    f"手: {[e['side'] for e in entries]}  "
                    f"人体: {body.tracked_count if body is not None else '-'}  "
                    f"包: {body.received if body is not None else '-'}  "
                    f"关节: {len(body_screens)} (确信 {len(sure_screens)}){depth_note}"
                )
    except KeyboardInterrupt:
        pass
    except ColorFeedError as error:
        print(f"彩色流中断：{error}")
    finally:
        if trace is not None:
            trace.close()
        if joints_trace is not None:
            joints_trace.close()
        if hands_trace is not None:
            hands_trace.close()
        if preview is not None:
            preview.close()
        if hand_worker is not None:
            hand_worker.shutdown(wait=True)
        if tracker is not None:
            tracker.close()
        if pose_tracker is not None:
            pose_tracker.close()
        if wrist_depth is not None:
            wrist_depth.close()
        if body is not None:
            body.close()
        if feed is not None:
            feed.close()
        if bridge is not None:
            bridge.terminate()
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
