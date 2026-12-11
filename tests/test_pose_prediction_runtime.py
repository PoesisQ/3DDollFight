"""Verify bundled DCT-Manifold-siMLPe runtime weights and single-source C# wiring."""

import xml.etree.ElementTree as ET
from pathlib import Path

import numpy as np

ROOT = Path(__file__).resolve().parents[1]
RUNTIME_MLP_CS = ROOT / "unity/Assets/AstraUnity/Runtime/PoseResidualMlp.cs"
LEGACY_DUP_CS = ROOT / "tools/pose_prediction/PoseResidualMlp.cs"
RUNTIME_WEIGHTS = ROOT / "unity/Assets/Resources/DollFight/PosePrediction/pose-mlp.bytes"
OUTPUT_WEIGHTS = ROOT / "outputs/pose-prediction/pose-mlp.bin"
SCORE_CSPROJ = ROOT / "tools/pose_prediction/ScoreKalman.csproj"
EXPECTED_PARAMS = 14 * 32 + 16 * 32 + 32 + 32 * 2


def test_runtime_manifold_weights_are_bundled_finite_and_in_sync():
    assert RUNTIME_WEIGHTS.is_file(), f"Missing Unity runtime weights: {RUNTIME_WEIGHTS}"
    assert OUTPUT_WEIGHTS.is_file(), f"Missing trained weights artifact: {OUTPUT_WEIGHTS}"
    runtime_bytes = RUNTIME_WEIGHTS.read_bytes()
    output_bytes = OUTPUT_WEIGHTS.read_bytes()
    assert len(runtime_bytes) == EXPECTED_PARAMS * 4
    assert runtime_bytes == output_bytes, (
        "Unity Resources pose-mlp.bytes is out of sync with outputs/pose-prediction/pose-mlp.bin"
    )
    weights = np.frombuffer(runtime_bytes, dtype="<f4")
    assert weights.shape == (EXPECTED_PARAMS,)
    assert np.isfinite(weights).all()


def test_pose_residual_mlp_uses_single_unity_runtime_source():
    assert RUNTIME_MLP_CS.is_file()
    assert not LEGACY_DUP_CS.exists(), (
        "Duplicate tools/pose_prediction/PoseResidualMlp.cs must not exist"
    )
    tree = ET.parse(SCORE_CSPROJ)
    compiles = [elem.attrib.get("Include", "") for elem in tree.findall(".//Compile")]
    assert "../../unity/Assets/AstraUnity/Runtime/PoseResidualMlp.cs" in compiles
    assert "../../unity/Assets/AstraUnity/Runtime/AstraPoseEstimator.cs" in compiles
