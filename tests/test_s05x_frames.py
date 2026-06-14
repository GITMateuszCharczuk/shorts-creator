"""05x frame ops against REAL ffmpeg/ffprobe (host bring-up). Integration-marked: excluded from
the GPU-free fast suite (the offline DAG monkeypatches these seams)."""
import subprocess

import pytest

from stages.s05x_vision.stage import _extract_frames, _frame_count


def _make_clip(path, *, frames=60, rate=30, size=128):
    subprocess.run(
        ["ffmpeg", "-y", "-v", "error", "-f", "lavfi",
         "-i", f"testsrc=duration={frames / rate}:size={size}x{size}:rate={rate}",
         "-pix_fmt", "yuv420p", str(path)],
        check=True)


@pytest.mark.integration
def test_frame_count_is_exact(tmp_path):
    clip = tmp_path / "render.mp4"
    _make_clip(clip, frames=60)
    assert _frame_count(clip) == 60


@pytest.mark.integration
def test_extract_frames_names_by_index_and_writes_valid_pngs(tmp_path):
    from PIL import Image
    clip = tmp_path / "render.mp4"
    _make_clip(clip, frames=60, size=128)
    indices = [0, 30, 59]                      # hook, mid, end-card (sample_frames' contract)
    paths = _extract_frames(clip, indices)
    # one PNG per index, named by the ORIGINAL index so 05x keyframe records line up
    assert [p.name for p in paths] == ["00000.png", "00030.png", "00059.png"]
    assert all(p.parent.name == "qc_frames" for p in paths)
    for p in paths:
        assert p.exists() and p.stat().st_size > 0
        with Image.open(p) as im:
            assert im.size == (128, 128)
