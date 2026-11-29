"""The hand trace, which only exists to be read by a person later.

``--trace-hands`` is written during a take the author is in the middle of, so a
malformed row is only discovered when the take is over and the CSV cannot be
read. These tests hold the shape: one row per hand per frame, a fixed number of
columns, and blanks rather than zeros where the packet said nothing - a wrist of
0, 0, 0 is a real place in the sensor's frame and must not be invented.
"""

from __future__ import annotations

import io
import sys
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

import run  # noqa: E402

COLUMNS = (
    "t,side,score,grip,curl,resent,"
    "x0,x1,x2,y0,y1,y2,z0,z1,z2,wx,wy,wz,body_wrist"
).split(",")


class FakeJointRow(dict):
    pass


class FakeBody:
    def __init__(self, rows):
        self._rows = rows

    def joint_rows(self):
        return self._rows


def entry(wrist=None):
    return {
        "side": "Right",
        "confidence": 0.87,
        "curls": [0.5] * 15,
        "basis": [1.0, 0.0, 0.0, 0.0, 1.0, 0.0, 0.0, 0.0, 1.0],
        **({"wrist": wrist} if wrist is not None else {}),
    }


class HandTraceTests(unittest.TestCase):
    def row(self, **kwargs):
        buffer = io.StringIO()
        run.trace_hand(
            buffer,
            kwargs.get("when", 12.5),
            "Right",
            kwargs.get("entry", entry([-212.4, 96.0, 1840.3])),
            kwargs.get("score", 0.87),
            kwargs.get("grip", 0.42),
            kwargs.get("resent", 0),
            kwargs.get("body", None),
        )
        return buffer.getvalue().strip().split(",")

    def test_a_row_has_the_columns_its_header_promises(self):
        self.assertEqual(len(self.row()), len(COLUMNS))

    def test_the_values_land_in_the_columns_that_name_them(self):
        cells = self.row()
        self.assertEqual(cells[COLUMNS.index("side")], "Right")
        self.assertEqual(cells[COLUMNS.index("score")], "0.87")
        self.assertEqual(cells[COLUMNS.index("grip")], "0.42")
        self.assertEqual(cells[COLUMNS.index("curl")], "0.50")
        self.assertEqual(cells[COLUMNS.index("wz")], "1840.3")

    def test_a_packet_without_a_wrist_leaves_the_columns_empty(self):
        cells = self.row(entry=entry())
        self.assertEqual(cells[COLUMNS.index("wx")], "")
        self.assertEqual(cells[COLUMNS.index("wz")], "")
        self.assertEqual(len(cells), len(COLUMNS))

    def test_the_body_wrist_status_is_the_one_sided_joint(self):
        body = FakeBody(
            [
                FakeJointRow(type=16, status=2),
                FakeJointRow(type=17, status=0),
            ]
        )
        self.assertEqual(self.row(body=body)[COLUMNS.index("body_wrist")], "0")
        self.assertEqual(run.body_joint_status(body, 16), 2)

    def test_no_body_is_not_the_same_as_a_missing_wrist(self):
        self.assertEqual(self.row()[COLUMNS.index("body_wrist")], "")
        self.assertEqual(run.body_joint_status(None, 17), "")

    def test_writing_without_a_trace_does_nothing(self):
        run.trace_hand(None, 1.0, "Left", entry(), 0.5, 0.0, 0, None)


if __name__ == "__main__":
    unittest.main()
