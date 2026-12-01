"""Local recording of the UDP inputs to a DollFight player, without camera images."""

import heapq
import struct
import time
import warnings

MAGIC = b"DollFightMotion\x01"
RECORD = struct.Struct("<QBH")  # host monotonic nanoseconds, body/hand, datagram length
BODY, HAND = 0, 1


class MotionWriter:
    def __init__(self, path):
        self.stream = path.open("wb", buffering=0)
        self.stream.write(MAGIC)

    def write(self, channel, packet):
        self.stream.write(RECORD.pack(time.perf_counter_ns(), channel, len(packet)) + packet)

    def close(self):
        self.stream.close()


def read_station(path, slot):
    with path.open("rb") as stream:
        if stream.read(len(MAGIC)) != MAGIC:
            raise ValueError(f"Unknown motion recording format in {path}")
        ports = (7001 + slot, 7011 + slot * 10)
        while header := stream.read(RECORD.size):
            if len(header) == RECORD.size:
                stamp, channel, length = RECORD.unpack(header)
                if channel not in (BODY, HAND) or length == 0:
                    raise ValueError(f"Invalid datagram header in {path}")
                payload = stream.read(length)
                if len(payload) == length:
                    yield stamp, ports[channel], payload
                    continue
            warnings.warn(f"Skipping incomplete final datagram in {path}", stacklevel=2)
            break


def session_packets(directory):
    paths = [directory / f"P{slot}-joints.dollmotion" for slot in (1, 2)]
    if not all(path.is_file() for path in paths):
        raise ValueError(
            f"Expected both P1-joints.dollmotion and P2-joints.dollmotion in {directory}"
        )
    streams = [read_station(path, slot) for slot, path in enumerate(paths)]
    first = None
    try:
        for stamp, port, payload in heapq.merge(*streams, key=lambda item: item[0]):
            if first is None:
                first = stamp
            yield (stamp - first) * 1e-9, port, payload
    finally:
        for stream in streams:
            stream.close()
