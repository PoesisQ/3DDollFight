import sys
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

from motion_packets import BODY, HAND, MotionWriter, session_packets  # noqa: E402


class MotionPacketTests(unittest.TestCase):
    def test_two_stations_keep_relative_start_times_empty_bodies_and_hand_cues(self):
        with tempfile.TemporaryDirectory() as folder:
            folder = Path(folder)
            writers = [MotionWriter(folder / f"P{i}-joints.dollmotion") for i in (1, 2)]
            body = b'{"version":1,"bodies":[]}'
            hand = b'{"version":4,"hands":[],"leg":{"capturedMs":105,"bodyId":37}}'
            with patch(
                "motion_packets.time.perf_counter_ns", side_effect=[10**9, 15 * 10**8, 2 * 10**9]
            ):
                writers[0].write(BODY, body)
                writers[1].write(HAND, hand)
                writers[0].write(HAND, hand)
            for writer in writers:
                writer.close()
            expected = [(0, 7001, body), (0.5, 7021, hand), (1, 7011, hand)]
            self.assertEqual(list(session_packets(folder)), expected)
            with (folder / "P2-joints.dollmotion").open("ab") as output:
                output.write(b"\x00\x01")
            with self.assertWarnsRegex(UserWarning, "incomplete final"):
                self.assertEqual(list(session_packets(folder)), expected)
