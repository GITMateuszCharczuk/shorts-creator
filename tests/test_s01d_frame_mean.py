"""01d per-clip mean-luma against REAL ffprobe signalstats (host bring-up). Integration-marked:
excluded from the GPU-free fast suite (the offline DAG has no motion clips, so the seam is unused
there)."""
import subprocess

import pytest

from stages.s01d_upscale.stage import _frame_mean


def _solid_clip(path, color, *, size=64, rate=30, dur=0.2):
    subprocess.run(
        ["ffmpeg", "-y", "-v", "error", "-f", "lavfi",
         "-i", f"color=c={color}:s={size}x{size}:d={dur}:r={rate}",
         "-pix_fmt", "yuv420p", str(path)],
        check=True)


@pytest.mark.integration
def test_frame_mean_tracks_brightness(tmp_path):
    clips = {c: tmp_path / f"{c}.mp4" for c in ("black", "gray", "white")}
    for c, p in clips.items():
        _solid_clip(p, c)
    b, g, w = (_frame_mean(clips[c]) for c in ("black", "gray", "white"))
    assert b < g < w               # mean luma is monotonic with brightness
    assert b < 40                  # near-black (limited-range Y ~16)
    assert 100 < g < 160           # mid-gray Y ~125
    assert w > 200                 # near-white Y ~235
