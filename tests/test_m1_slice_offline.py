import json
import shutil
from pathlib import Path

import pytest

FIX = Path(__file__).parent / "fixtures" / "m1"


@pytest.mark.skipif(shutil.which("ffmpeg") is None, reason="ffmpeg required for render")
def test_m1_slice_produces_mp4(run_dir, tmp_path):
    from tests.helpers.m1 import run_m1_slice  # thin harness wiring fakes + StageTimer

    timing = tmp_path / "timing.jsonl"
    result = run_m1_slice(run_dir=run_dir, seed=7, fixtures=FIX, timing_log=timing)
    mp4 = run_dir / result["render"]
    assert mp4.exists() and mp4.stat().st_size > 0
    stages_timed = {json.loads(line)["stage"] for line in timing.read_text().splitlines()}
    assert {"00a", "00b", "02", "03", "05"}.issubset(stages_timed)


@pytest.mark.skipif(shutil.which("ffmpeg") is None, reason="ffmpeg required for render")
def test_persisted_render_manifest_is_post_finishing(run_dir, tmp_path):
    """05 persists the PRIMARY cut's render_manifest.json for the downstream consumers (05x
    keyframe sampling, 05b's probe()). It must be the FINISHED manifest — the one actually
    rendered — so it carries inject_finishing's `end_card` region (probe()'s cta_rect_from_manifest
    REQUIRES it, and 05x compares keyframes against what was really rendered)."""
    from tests.helpers.m1 import run_m1_slice

    run_m1_slice(run_dir=run_dir, seed=7, fixtures=FIX, timing_log=tmp_path / "timing.jsonl")
    manifest = json.loads((run_dir / "render_manifest.json").read_text())
    regions = [r for s in manifest["scenes"] for r in s.get("regions", [])]
    assert any(r.get("name") == "end_card" for r in regions), (
        "persisted render_manifest.json lacks the inject_finishing end_card region — "
        "it was persisted PRE-finishing, which breaks probe()/05x")
    # the loop bridge is part of finishing too — confirm we persisted the finished manifest
    assert manifest.get("loop", {}).get("bridge") is True
