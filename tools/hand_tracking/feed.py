"""Colour sources for the hand tracker.

``ColorFeed`` reads the raw RGB stream the bridge publishes on ``--color-port``.
``UvcFeed`` reads the camera's own UVC interface instead, because that path is
roughly five times cheaper on the USB bus (see the class docstring).
"""

from __future__ import annotations

import select
import socket
import struct
import threading
import time

import numpy as np

MAGIC = b"DFCF"
HEADER = struct.Struct("<4sIIIII")  # magic, width, height, index, timestamp low, timestamp high


class ColorFeedError(RuntimeError):
    pass


def _recv_exact(connection: socket.socket, size: int) -> bytes:
    buffer = bytearray(size)
    view = memoryview(buffer)
    received = 0
    while received < size:
        count = connection.recv_into(view[received:], size - received)
        if count == 0:
            raise ColorFeedError("colour feed closed by the bridge")
        received += count
    return bytes(buffer)


class ColorFeed:
    """Blocking reader for the bridge's 24-byte header + RGB24 payload."""

    def __init__(self, host: str = "127.0.0.1", port: int = 7005, timeout: float = 10.0):
        self.address = (host, port)
        self.timeout = timeout
        self.connection: socket.socket | None = None

    def connect(self) -> None:
        connection = socket.create_connection(self.address, timeout=self.timeout)
        connection.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)
        connection.settimeout(None)
        self.connection = connection

    def close(self) -> None:
        if self.connection is not None:
            try:
                self.connection.close()
            finally:
                self.connection = None

    def read(self):
        if self.connection is None:
            raise ColorFeedError("colour feed is not connected")
        header = _recv_exact(self.connection, HEADER.size)
        magic, width, height, index, low, high = HEADER.unpack(header)
        if magic != MAGIC:
            raise ColorFeedError(f"bad colour header magic {magic!r}")
        if not (0 < width <= 4096 and 0 < height <= 4096):
            raise ColorFeedError(f"bad colour frame size {width}x{height}")
        payload = _recv_exact(self.connection, width * height * 3)
        image = np.frombuffer(payload, dtype=np.uint8).reshape(height, width, 3)
        return width, height, index, (high << 32) | low, image

    def read_latest(self, max_skip: int = 30):
        """Return the newest frame, dropping any the caller was too slow to take.

        The camera keeps producing while the previous frame is being processed.
        Reading strictly in order leaves that backlog on the socket, so the
        preview and the hand data drift further behind the person with every
        second of heavy processing. Skipping to the newest frame holds the delay
        at one frame however slow the caller is: the skipped frames could not
        have been processed in time anyway.
        """
        frame = self.read()
        skipped = 0
        while skipped < max_skip and self._pending():
            frame = self.read()
            skipped += 1
        return frame

    def _pending(self) -> bool:
        """True only when a frame is waiting, not when the bridge has hung up.

        ``select`` cannot tell data from end-of-file, so peek at one byte: a
        closed connection is readable but yields nothing, and treating that as
        another frame would turn a normal shutdown into a read error.
        """
        connection = self.connection
        if connection is None:
            return False
        try:
            ready, _, _ = select.select([connection], [], [], 0)
        except (OSError, ValueError):
            return False
        if not ready:
            return False
        try:
            return bool(connection.recv(1, socket.MSG_PEEK))
        except (BlockingIOError, InterruptedError):
            return False
        except OSError:
            return False

    def __enter__(self) -> ColorFeed:
        self.connect()
        return self

    def __exit__(self, *_) -> None:
        self.close()


def directshow_names() -> list[str]:
    """DirectShow device names in the order OpenCV indexes them."""
    try:
        from pygrabber.dshow_graph import FilterGraph
    except Exception:  # noqa: BLE001 - pygrabber is optional
        return []
    try:
        return list(FilterGraph().get_input_devices())
    except Exception:  # noqa: BLE001
        return []


def astra_uvc_indices() -> list[int]:
    """Indices of the Astra colour interfaces only.

    The Astra colour interface announces itself as "USB Camera"; the laptop's
    built-in webcam is "USB2.0 HD UVC WebCam", which also contains "USB", so a
    substring test would grab the wrong device - exactly the mistake that once
    opened the built-in camera in the middle of a session.
    """
    wanted = []
    for index, name in enumerate(directshow_names()):
        lowered = name.strip().lower()
        if lowered.startswith("usb camera") or "astra" in lowered:
            wanted.append(index)
    return wanted


class UvcFeed:
    """Colour frames read straight from the camera's UVC interface (MJPG).

    Frames come out as **RGB**, exactly like ``ColorFeed``: the rest of the
    pipeline assumes RGB (MediaPipe declares its input as SRGB, and the preview
    flips the array once for OpenCV). Handing it the raw BGR frames OpenCV
    decodes is what turned both preview windows purple.

    The SDK's colour stream is raw RGB24: 640x480 costs about 16 MB/s, and two
    of them share one USB 2.0 hub with two depth streams - the loser then
    reports full-size frames with every pixel zero. MJPG carries the same
    picture in about 3 MB/s, which is why the dual-camera rig uses this path
    and leaves the depth interface (060F) entirely to the bridge. The colour
    interface (050F) is separate, so the two do not fight over the camera.

    A thread keeps only the newest frame: ``read_latest`` must never hand back
    a backlog, or the hands drift further behind the player every second.
    """

    def __init__(self, index: int, width: int = 640, height: int = 480, fps: int = 30):
        self.index = int(index)
        self.width = width
        self.height = height
        self.fps = fps
        self.capture = None
        self.frames = 0
        self._cv2 = None
        self._stamp = 0.0
        self._frame = None
        self._seen = 0
        self._running = False
        self._thread = None
        self._changed = threading.Condition()
        self._last_ok = 0.0
        self.reopens = 0

    def connect(self) -> None:
        import cv2

        capture = cv2.VideoCapture(self.index, cv2.CAP_DSHOW)
        if not capture.isOpened():
            capture.release()
            raise ColorFeedError(
                f"打不开 UVC 摄像头 {self.index}：确认没有别的程序（预览、Unity）占着它"
            )
        capture.set(cv2.CAP_PROP_FOURCC, cv2.VideoWriter_fourcc(*"MJPG"))
        capture.set(cv2.CAP_PROP_FRAME_WIDTH, self.width)
        capture.set(cv2.CAP_PROP_FRAME_HEIGHT, self.height)
        capture.set(cv2.CAP_PROP_FPS, self.fps)
        capture.set(cv2.CAP_PROP_BUFFERSIZE, 1)
        self.capture = capture
        self._cv2 = cv2
        self._running = True
        self._last_ok = time.perf_counter()
        self._thread = threading.Thread(target=self._run, daemon=True)
        self._thread.start()

    def _reopen(self) -> None:
        """Drop and reopen the capture, in the reader thread only.

        Opening the *depth* interface next door (the bridge does it at startup
        and again whenever it self-heals) resets the whole USB device. The
        colour handle then stays "open" but stops delivering frames, and the
        old code read that as a dead camera and shut the preview window down.
        Releasing and re-opening costs half a second and brings the picture
        back on its own.
        """
        if self._cv2 is None or not self._running:
            return
        try:
            self.capture.release()
        except Exception:  # noqa: BLE001 - a grumpy driver must not kill the thread
            pass
        time.sleep(0.35)
        if not self._running:
            return
        capture = self._cv2.VideoCapture(self.index, self._cv2.CAP_DSHOW)
        if capture.isOpened():
            capture.set(self._cv2.CAP_PROP_FOURCC, self._cv2.VideoWriter_fourcc(*"MJPG"))
            capture.set(self._cv2.CAP_PROP_FRAME_WIDTH, self.width)
            capture.set(self._cv2.CAP_PROP_FRAME_HEIGHT, self.height)
            capture.set(self._cv2.CAP_PROP_FPS, self.fps)
            capture.set(self._cv2.CAP_PROP_BUFFERSIZE, 1)
        self.capture = capture
        self.reopens += 1
        self._last_ok = time.perf_counter()

    def _run(self) -> None:
        while self._running:
            ok, image = self.capture.read()
            if not ok or image is None:
                time.sleep(0.02)
                # Two seconds of nothing is not a dropped frame, it is a link
                # that was reset under us. Reopen instead of letting read_latest
                # tear the preview window down; that window is the only place
                # the player can see whether the camera is alive at all.
                if time.perf_counter() - self._last_ok > 2.0:
                    self._reopen()
                continue
            self._last_ok = time.perf_counter()
            image = self._cv2.cvtColor(image, self._cv2.COLOR_BGR2RGB)
            # The two colour interfaces disagree about left and right: the UVC
            # picture and the SDK colour stream are reflections of each other.
            # Chamfer-matching a dumped depth frame against a UVC frame lines
            # them up only after the UVC one is flipped (identity is out by
            # ~24 px and scores worse), and the depth frame agrees with the SDK
            # colour - which is why the single-camera preview, drawn straight
            # from depthPosition, sat on the player.
            #
            # Everything downstream was tuned in that frame and still is: the
            # bridge projects the joints into it, --mirror swaps MediaPipe's
            # handedness for it, and assign_sides reads the body's wrists in it.
            # So the UVC frame is flipped back to match, once, here at the
            # source. That is what makes the two-camera preview the
            # single-camera preview with a second window, instead of a skeleton
            # reflected across the player and hands paired the wrong way round.
            #
            # Fixing this by negating the joint x instead only moves the
            # skeleton: the picture itself would still be handed the other way,
            # so MediaPipe's labels and the palm frame would stay mirrored.
            image = np.ascontiguousarray(image[:, ::-1])
            with self._changed:
                self._frame = image
                self.frames += 1
                self._stamp = time.perf_counter()
                self._changed.notify_all()

    def read_latest(self, timeout: float = 8.0):
        """Block until a frame newer than the previous call is available."""
        deadline = time.time() + timeout
        with self._changed:
            while self._frame is None or self.frames == self._seen:
                remaining = deadline - time.time()
                if remaining <= 0:
                    raise ColorFeedError(
                        f"UVC 摄像头 {self.index} 没有画面（{timeout:.0f} 秒无帧，"
                        f"已重开 {self.reopens} 次）"
                    )
                self._changed.wait(remaining)
            image = self._frame
            self._seen = self.frames
        height, width = image.shape[:2]
        return width, height, self.frames, int(self._stamp * 1000), image

    def close(self) -> None:
        self._running = False
        if self._thread is not None:
            self._thread.join(timeout=1.5)
            self._thread = None
        if self.capture is not None:
            try:
                self.capture.release()
            finally:
                self.capture = None

    def __enter__(self) -> UvcFeed:
        self.connect()
        return self

    def __exit__(self, *_) -> None:
        self.close()
