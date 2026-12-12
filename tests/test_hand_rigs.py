"""Every character in the roster must expose a full hand to the retargeter.

The retargeter falls back from Unity's Humanoid finger slots to a name lookup,
and when both miss it only logs a warning: hand tracking keeps running and the
fingers simply never move. That failure is invisible in the data files and only
shows up as "the avatar has no hand bones" several rounds later, so it is
checked here for all four characters rather than just the one the default match
loads.
"""

from __future__ import annotations

import json
import struct
import subprocess
import sys
from pathlib import Path

import pytest

ROOT = Path(__file__).resolve().parents[1]
CATALOG = ROOT / "unity/Assets/Resources/DollFight/Characters.json"


@pytest.mark.parametrize(
    ("extension", "bindings", "first_thumb"),
    [
        (
            "VRM",
            [{"bone": "leftThumbProximal", "node": 0}, {"bone": "rightIndexDistal", "node": 1}],
            "Proximal",
        ),
        (
            "VRMC_vrm",
            {"leftThumbMetacarpal": {"node": 0}, "rightIndexDistal": {"node": 1}},
            "Metacarpal",
        ),
    ],
)
def test_vrm_hand_slots_require_an_existing_node(
    tmp_path, monkeypatch, extension, bindings, first_thumb
):
    monkeypatch.syspath_prepend(str(ROOT))
    from tools.audit_hand_rigs import vrm_bones

    document = {
        "nodes": [{"name": "J_Bip_L_Thumb1"}],
        "extensions": {extension: {"humanoid": {"humanBones": bindings}}},
    }
    payload = json.dumps(document).encode("utf-8")
    payload += b" " * (-len(payload) % 4)
    path = tmp_path / "hand.vrm"
    path.write_bytes(
        struct.pack("<4sIII4s", b"glTF", 2, 20 + len(payload), len(payload), b"JSON") + payload
    )
    bones, thumb = vrm_bones(path)
    assert thumb[0] == first_thumb
    assert "leftthumb" + first_thumb.lower() in bones
    assert "rightindexdistal" not in bones


@pytest.mark.skipif(not CATALOG.exists(), reason="Unity character catalog not present")
def test_every_character_has_fifteen_joints_per_hand():
    result = subprocess.run(
        [sys.executable, str(ROOT / "tools/audit_hand_rigs.py")],
        capture_output=True,
        text=True,
        check=False,
    )
    output = result.stdout + result.stderr
    if "skipped:" in output or "No character assets available" in output:
        pytest.skip("character assets are not available in this checkout")
    assert result.returncode == 0, output
    assert output.count("/15") >= 8, output  # four characters, two hands
    assert "All characters expose both hands" in output, output
