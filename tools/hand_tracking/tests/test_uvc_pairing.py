"""Routing from the Unity preview arguments to the physical DirectShow index."""

import sys
from pathlib import Path
from types import SimpleNamespace
from unittest.mock import Mock

import pytest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import run  # noqa: E402


@pytest.mark.parametrize(
    ("order", "label", "ordinal", "index", "expected"),
    [
        ("2,1", "P1", 1, -1, 7),
        ("2,1", "P2", 2, -1, 4),
        (None, "P1", 1, -1, 4),
        ("1,1", "P2", 2, -1, 7),
        ("2,1", "P1", 1, 9, 9),
        ("2,1", "", 1, -1, 4),
    ],
)
def test_preview_routing(tmp_path, monkeypatch, order, label, ordinal, index, expected):
    monkeypatch.setenv("LOCALAPPDATA", str(tmp_path))
    if order:
        directory = tmp_path / "3DDollFight"
        directory.mkdir()
        (directory / "preview-cameras.txt").write_text(order, encoding="utf-8-sig")
    enumerate_uvc = Mock(return_value=[4, 7])
    camera = Mock()
    monkeypatch.setattr(run, "astra_uvc_indices", enumerate_uvc)
    monkeypatch.setattr(run, "UvcFeed", camera)
    args = SimpleNamespace(uvc_ordinal=ordinal, uvc_index=index, label=label)
    run.connect_uvc(args)
    camera.assert_called_once_with(expected)
    if index >= 0:
        enumerate_uvc.assert_not_called()


def test_partial_enumeration_and_failed_open_are_retried(monkeypatch):
    monkeypatch.setattr(run, "local_preview_order", lambda: (2, 1))
    monkeypatch.setattr(run, "astra_uvc_indices", Mock(side_effect=[[4], [4, 7], [6, 9]]))
    monkeypatch.setattr(run.time, "sleep", lambda _: None)
    camera = Mock()
    camera.return_value.connect.side_effect = [run.ColorFeedError("USB reset"), None]
    monkeypatch.setattr(run, "UvcFeed", camera)
    run.connect_uvc(SimpleNamespace(uvc_ordinal=2, uvc_index=-1, label="P2"))
    assert [call.args[0] for call in camera.call_args_list] == [4, 6]
