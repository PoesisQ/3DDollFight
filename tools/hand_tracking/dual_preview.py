"""Framing check for both Astra cameras, read straight from their UVC interface.

This is a *camera aiming* tool now, not the game's preview. The dual-camera game
runs one ``run.py --preview`` per player, which draws the body skeleton and the
hand landmarks on the picture - the same single-camera pipeline, twice. Use this
when you only want to see where the two cameras point, without starting the
trackers or touching any UDP port.

Why it reads UVC instead of the bridge: the Astra SDK only hands out pixels for
the *last* colour stream it opens inside one process (sensor0 reported a healthy
20 fps while every pixel was zero). Two processes do not have that limit, which
is why the game no longer needs this detour - but a standalone framing check
still wins from opening the two UVC cameras (interface 050F) with OpenCV and
leaving the depth interface (060F) alone. They are separate USB interfaces on
the same camera.

Only the Astra cameras are opened. Their DirectShow name is "USB Camera"; the
built-in webcam, a capture card or OBS all look like ordinary UVC devices on the
same index list, and none of them should be touched just to check framing.

Standalone use::

    python dual_preview.py                   # two Astra panels, nothing else
    python dual_preview.py --start-bridge    # also start the body stream

Keys: q or Esc closes the window (and stops the bridge if this script started
it).
"""

from __future__ import annotations

import argparse
import os
import subprocess
import threading
import time
from collections import deque
from pathlib import Path

import numpy as np

HERE = Path(__file__).resolve().parent
REPO = HERE.parent.parent
DEFAULT_BRIDGE = (
    REPO
    / "integrations"
    / "astra-unity-bridge"
    / "build"
    / "bin"
    / "Release"
    / "AstraUnityBridge.exe"
)


def parse_args() -> argparse.Namespace:
    parser = argparse.ArgumentParser(description="Astra dual-camera preview (UVC)")
    parser.add_argument(
        "--indices", default="", help="comma separated OpenCV indices, overrides the name filter"
    )
    parser.add_argument(
        "--start-bridge", action="store_true", help="launch AstraUnityBridge --dual before showing"
    )
    parser.add_argument(
        "--bridge", type=Path, default=DEFAULT_BRIDGE, help="path to AstraUnityBridge.exe"
    )
    parser.add_argument("--license", type=Path, default=None, help="body tracking license file")
    parser.add_argument("--width", type=int, default=640, help="capture width")
    parser.add_argument("--height", type=int, default=480, help="capture height")
    parser.add_argument(
        "--panel-height", type=int, default=420, help="height of each panel on screen"
    )
    parser.add_argument("--fps", type=int, default=30, help="requested capture rate")
    return parser.parse_args()


def resolve_license(explicit: Path | None) -> Path | None:
    """Same lookup order as run.py and the Unity panel."""
    if explicit is not None:
        return explicit
    value = os.environ.get("ASTRA_BODY_LICENSE", "").strip()
    if value:
        candidate = Path(value)
        if candidate.is_file():
            return candidate
    lab = os.environ.get("ASTRA_LAB_ENV", "").strip()
    if lab:
        candidate = Path(lab) / "astra-body-license.txt"
        if candidate.is_file():
            return candidate
    return None


def start_bridge(args: argparse.Namespace) -> subprocess.Popen:
    if not args.bridge.exists():
        raise SystemExit(f"找不到发送程序：{args.bridge}\n先运行 Build-Bridge.cmd")
    # No --color-port: the bridge sends body data only, the pictures come from
    # UVC below. Two SDK colour streams are exactly what produced the black
    # sensor0 panel.
    command = [str(args.bridge), "--dual"]
    license_path = resolve_license(args.license)
    if license_path:
        command += ["--license", str(license_path)]
        print(f"使用身体跟踪授权：{license_path}")
    else:
        print("未找到授权文件，按 SDK 内置试用运行。")
    print("启动：" + " ".join(command))
    return subprocess.Popen(command, cwd=str(args.bridge.parent))


class Camera:
    """One UVC camera, captured on its own thread so a stalled device cannot
    freeze the other picture."""

    def __init__(self, index: int, width: int, height: int, fps: int, name: str = ""):
        self.index = index
        self.name = name
        self.width = width
        self.height = height
        self.fps = fps
        self.cap = None
        self.image: np.ndarray | None = None
        self.frames = 0
        self.size = (0, 0)
        self.error: str | None = None
        self.lock = threading.Lock()
        self.stop = threading.Event()
        self.thread: threading.Thread | None = None
        self.stamps: deque[float] = deque(maxlen=30)

    def open(self) -> bool:
        import cv2

        cap = cv2.VideoCapture(self.index, cv2.CAP_DSHOW)
        if not cap.isOpened():
            cap.release()
            return False
        # MJPEG keeps the USB payload around 5 MB/s instead of 18 MB/s for raw
        # YUY2. With two cameras and two depth streams on one controller that
        # difference is the difference between stable and "USB control request
        # failed".
        cap.set(cv2.CAP_PROP_FOURCC, cv2.VideoWriter_fourcc(*"MJPG"))
        cap.set(cv2.CAP_PROP_FRAME_WIDTH, self.width)
        cap.set(cv2.CAP_PROP_FRAME_HEIGHT, self.height)
        cap.set(cv2.CAP_PROP_FPS, self.fps)
        cap.set(cv2.CAP_PROP_BUFFERSIZE, 1)
        ok, frame = cap.read()
        if not ok or frame is None:
            cap.release()
            return False
        self.cap = cap
        with self.lock:
            self.image = frame
            self.size = (frame.shape[1], frame.shape[0])
        return True

    def start(self) -> None:
        self.thread = threading.Thread(target=self._run, name=f"camera{self.index}", daemon=True)
        self.thread.start()

    def _run(self) -> None:
        while not self.stop.is_set():
            ok, frame = self.cap.read()
            if not ok or frame is None:
                # A single drop is normal for UVC; only a run of them means the
                # device went away.
                time.sleep(0.02)
                with self.lock:
                    if self.error is None:
                        self.error = "read failed"
                continue
            now = time.time()
            with self.lock:
                self.image = frame
                self.frames += 1
                self.stamps.append(now)
                self.error = None

    def snapshot(self):
        with self.lock:
            image = None if self.image is None else self.image.copy()
            fps = 0.0
            if len(self.stamps) >= 2:
                span = self.stamps[-1] - self.stamps[0]
                if span > 0:
                    fps = (len(self.stamps) - 1) / span
            return image, self.frames, fps, self.error

    def close(self) -> None:
        self.stop.set()
        if self.thread is not None:
            self.thread.join(timeout=1.5)
        if self.cap is not None:
            self.cap.release()
            self.cap = None


def list_input_devices() -> list[str]:
    """DirectShow device names in the same order OpenCV indexes them.

    The Astra colour interface is called "USB Camera". A machine usually has
    other cameras too (the built-in webcam is "USB2.0 HD UVC WebCam" here), and
    OpenCV cannot tell them apart by index - so read the names first and never
    open anything that is not an Astra.
    """
    try:
        from pygrabber.dshow_graph import FilterGraph
    except Exception:
        return []
    try:
        return list(FilterGraph().get_input_devices())
    except Exception:
        return []


def is_astra(name: str) -> bool:
    lowered = name.strip().lower()
    return "astra" in lowered or lowered == "usb camera"


def open_cameras(args: argparse.Namespace) -> list[Camera]:
    """Open the two Astra cameras and nothing else.

    ``--indices`` is the escape hatch for the case where the names cannot be
    read at all; without it every non-Astra camera is skipped untouched.
    """
    wanted = [int(part) for part in args.indices.replace(" ", "").split(",") if part]
    devices = [] if wanted else list_input_devices()
    if wanted:
        labels = {index: f"index {index}" for index in wanted}
    elif devices:
        print("DirectShow 摄像头：")
        for index, name in enumerate(devices):
            mark = "Astra" if is_astra(name) else "跳过（不是 Astra）"
            print(f"  {index}  {name}  [{mark}]")
        labels = {index: name for index, name in enumerate(devices) if is_astra(name)}
        if len(labels) < 2:
            raise SystemExit(
                f"只认出 {len(labels)} 台 Astra 彩色摄像头。"
                '确认两台相机都插好；如果设备名不是 "USB Camera"，用 --indices 指定索引。'
            )
    else:
        raise SystemExit(
            "读不到摄像头名称（缺 pygrabber）。运行 "
            "`uv pip install pygrabber` 后重试，或用 --indices 指定两台 Astra 的索引。"
        )

    cameras: list[Camera] = []
    for index, name in labels.items():
        camera = Camera(index, args.width, args.height, args.fps, name)
        if camera.open():
            cameras.append(camera)
            print(f"已打开 {index}  {name}  {camera.size[0]}x{camera.size[1]}")
        else:
            print(f"打不开 {index}  {name} —— 这台相机的 USB 链路可能卡住了，拔插后再试")
    if not cameras:
        raise SystemExit(
            "两台 Astra 都打不开。拔掉重插，并确认没有别的程序"
            "（相机、微信、Orbbec Viewer）占着它们。"
        )
    if len(cameras) < 2:
        print("只开了一台，先看这一台的画面；另一台修好后再跑一次。")
    return cameras


def panel(
    image: np.ndarray | None, label: str, frames: int, fps: float, error: str | None, height: int
) -> np.ndarray:
    """One camera as a fixed-size BGR tile with its label burned in."""
    tile = np.full((height, int(height * 4 / 3), 3), 24, dtype=np.uint8)
    if image is not None:
        import cv2

        bgr = np.ascontiguousarray(image)
        scale = min(tile.shape[0] / bgr.shape[0], tile.shape[1] / bgr.shape[1])
        size = (max(1, int(bgr.shape[1] * scale)), max(1, int(bgr.shape[0] * scale)))
        resized = cv2.resize(bgr, size, interpolation=cv2.INTER_AREA)
        top = (tile.shape[0] - resized.shape[0]) // 2
        left = (tile.shape[1] - resized.shape[1]) // 2
        tile[top : top + resized.shape[0], left : left + resized.shape[1]] = resized
    # Framing guide: the tracker wants a full body at 1.5-3 m, which roughly
    # fills the middle of the frame.
    margin_x, margin_y = int(tile.shape[1] * 0.14), int(tile.shape[0] * 0.08)
    _rectangle(
        tile,
        (margin_x, margin_y),
        (tile.shape[1] - margin_x, tile.shape[0] - margin_y),
        (0, 220, 255),
        1,
    )
    _text(tile, label, (10, 24), 0.7, (255, 255, 255), 2)
    state = error if error else f"frame {frames}  {fps:4.1f} fps"
    _text(
        tile,
        state,
        (10, tile.shape[0] - 12),
        0.55,
        (80, 80, 255) if image is None else (180, 255, 180),
        1,
    )
    if image is None:
        _text(
            tile,
            "waiting for frames...",
            (tile.shape[1] // 2 - 120, tile.shape[0] // 2),
            0.7,
            (200, 200, 200),
            2,
        )
    elif float(image.mean()) < 1.5:
        # With UVC a black picture is a real black picture: the lens is covered,
        # the exposure is zero, or the camera sits in the dark.
        _text(
            tile,
            "BLACK IMAGE: lens covered / exposure 0",
            (tile.shape[1] // 2 - 230, tile.shape[0] // 2),
            0.6,
            (80, 80, 255),
            2,
        )
    return tile


def _rectangle(
    tile: np.ndarray,
    top_left: tuple[int, int],
    bottom_right: tuple[int, int],
    color: tuple[int, int, int],
    thickness: int,
) -> None:
    import cv2

    cv2.rectangle(tile, top_left, bottom_right, color, thickness)


def _text(
    tile: np.ndarray,
    text: str,
    origin: tuple[int, int],
    scale: float,
    color: tuple[int, int, int],
    thickness: int,
) -> None:
    import cv2

    cv2.putText(
        tile, text, origin, cv2.FONT_HERSHEY_SIMPLEX, scale, (0, 0, 0), thickness + 2, cv2.LINE_AA
    )
    cv2.putText(tile, text, origin, cv2.FONT_HERSHEY_SIMPLEX, scale, color, thickness, cv2.LINE_AA)


def main() -> int:
    args = parse_args()
    try:
        import cv2
    except ImportError:
        raise SystemExit("缺少 opencv：先运行 tools\\hand_tracking\\install.cmd") from None

    bridge = start_bridge(args) if args.start_bridge else None
    cameras: list[Camera] = []
    try:
        if bridge is not None:
            time.sleep(1.5)
            if bridge.poll() is not None:
                raise SystemExit(
                    "发送程序启动失败，检查摄像头是不是被别的程序占着，或者换一个 USB 口。"
                )
        cameras = open_cameras(args)
        for camera in cameras:
            camera.start()

        title = "Astra camera preview (UVC)  q = quit"
        while True:
            tiles = []
            for camera in cameras:
                image, frames, fps, error = camera.snapshot()
                tiles.append(
                    panel(
                        image,
                        f"CAM {camera.index}  {camera.name}".strip(),
                        frames,
                        fps,
                        error,
                        args.panel_height,
                    )
                )
            cv2.imshow(title, np.hstack(tiles))
            key = cv2.waitKey(1) & 0xFF
            if key in (27, ord("q")):
                break
            if cv2.getWindowProperty(title, cv2.WND_PROP_VISIBLE) < 1:
                break
    except KeyboardInterrupt:
        pass
    finally:
        for camera in cameras:
            camera.close()
        if bridge is not None and bridge.poll() is None:
            bridge.terminate()
            try:
                bridge.wait(timeout=3)
            except subprocess.TimeoutExpired:
                bridge.kill()
        try:
            import cv2

            cv2.destroyAllWindows()
        except Exception:
            pass
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
