"""05b ProbeResult contract + the ffprobe/loudnorm/blackdetect parsers.

Two layers (CLAUDE.md testing discipline):
  1. PURE parser unit tests — fed CAPTURED ffmpeg/ffprobe text (no ffmpeg, no network) so they
     run in the GPU-free CI suite. The captures below are real ffmpeg 8.x output.
  2. ONE @pytest.mark.integration test — runs real ffmpeg against tiny lavfi-generated assets;
     CI skips it (`-m 'not integration'`).
"""
import subprocess

import pytest

from shared.safety.probe import (
    ProbeResult,
    cta_rect_from_manifest,
    parse_black_spans,
    parse_duration,
    parse_loudnorm,
    parse_silences,
    probe,
    projected_from_manifest,
)

# --- captured real ffmpeg 8.x output (verbatim) -------------------------------------------------

_LOUDNORM_STDERR = """\
[Parsed_loudnorm_0 @ 000001e7c2a30b80]\x20
{
\t"input_i" : "-21.82",
\t"input_tp" : "-16.08",
\t"input_lra" : "0.00",
\t"input_thresh" : "-31.82",
\t"output_i" : "-23.97",
\t"output_tp" : "-18.26",
\t"output_lra" : "0.00",
\t"output_thresh" : "-33.97",
\t"normalization_type" : "linear",
\t"target_offset" : "-0.03"
}
[out#0/null @ 000001e7c2a30000] video:0KiB audio:752KiB muxing overhead: unknown
"""

_SILENCE_STDERR = """\
[Parsed_silencedetect_0 @ 000002ca9e70f980] silence_start: 0.999958
[Parsed_silencedetect_0 @ 000002ca9e70f980] silence_end: 2.005333 | silence_duration: 1.005375
"""

# a trailing silence with NO silence_end (runs to EOF)
_SILENCE_TRAILING_STDERR = """\
[Parsed_silencedetect_0 @ 0x1] silence_start: 0.500000
[Parsed_silencedetect_0 @ 0x1] silence_end: 1.000000 | silence_duration: 0.500000
[Parsed_silencedetect_0 @ 0x1] silence_start: 4.500000
"""

_BLACK_STDERR = (
    "[Parsed_blackdetect_0 @ 00000291b81ddec0] "
    "black_start:0 black_end:1 black_duration:1\n"
)

_FFPROBE_STDOUT = """\
{
    "format": {
        "filename": "vid.mp4",
        "duration": "2.000000",
        "size": "3231"
    }
}
"""


# --- parser unit tests (CI-safe, no ffmpeg) -----------------------------------------------------

def test_parse_loudnorm_pulls_input_i_and_input_tp():
    integrated_lufs, true_peak_dbtp = parse_loudnorm(_LOUDNORM_STDERR)
    assert integrated_lufs == -21.82
    assert true_peak_dbtp == -16.08


def test_parse_loudnorm_takes_the_last_json_block():
    # an earlier brace (e.g. a noisy banner) must not fool the slice — we take the FINAL block.
    noisy = "garbage {not: json}\n" + _LOUDNORM_STDERR
    integrated_lufs, true_peak_dbtp = parse_loudnorm(noisy)
    assert (integrated_lufs, true_peak_dbtp) == (-21.82, -16.08)


def test_parse_loudnorm_raises_when_no_json():
    with pytest.raises(ValueError):
        parse_loudnorm("ffmpeg banner only, no loudnorm block")


def test_parse_silences_pairs_start_and_end():
    spans = parse_silences(_SILENCE_STDERR, clip_duration_s=2.5)
    assert spans == [(0.999958, 2.005333)]


def test_parse_silences_handles_trailing_silence_to_eof():
    spans = parse_silences(_SILENCE_TRAILING_STDERR, clip_duration_s=5.0)
    assert spans == [(0.5, 1.0), (4.5, 5.0)]  # last span closes at the clip duration


def test_parse_silences_empty_when_no_silence():
    assert parse_silences("nothing here", clip_duration_s=3.0) == []


def test_parse_black_spans_pairs_colon_joined_bounds():
    assert parse_black_spans(_BLACK_STDERR) == [(0.0, 1.0)]


def test_parse_black_spans_multiple_and_empty():
    text = ("[bd] black_start:1.0 black_end:1.5 black_duration:0.5\n"
            "[bd] black_start:3.25 black_end:3.5 black_duration:0.25\n")
    assert parse_black_spans(text) == [(1.0, 1.5), (3.25, 3.5)]
    assert parse_black_spans("no black here") == []


def test_parse_duration_reads_format_duration():
    assert parse_duration(_FFPROBE_STDOUT) == 2.0


# --- render_manifest reader unit tests ----------------------------------------------------------

def _manifest_with_end_card():
    return {
        "fps": 30,
        "scenes": [
            {"start": 0.0, "end": 2.0, "kind": "item", "regions": [
                {"name": "bg_media", "rect": {"x": 0, "y": 0, "w": 1080, "h": 1920}}]},
            {"start": 2.0, "end": 4.5, "kind": "item", "regions": [
                {"name": "caption", "rect": {"x": 0, "y": 1574, "w": 1080, "h": 230}},
                {"name": "end_card", "rect": {"x": 90, "y": 1340, "w": 900, "h": 300}}]},
        ],
    }


def test_projected_from_manifest_is_last_scene_end():
    assert projected_from_manifest(_manifest_with_end_card()) == 4.5


def test_projected_from_manifest_empty_scenes_is_zero():
    assert projected_from_manifest({"scenes": []}) == 0.0


def test_cta_rect_from_manifest_reads_end_card_region():
    rect = cta_rect_from_manifest(_manifest_with_end_card())
    assert rect == {"x": 90, "y": 1340, "w": 900, "h": 300}


def test_cta_rect_from_manifest_raises_when_no_end_card():
    bare = {"scenes": [{"start": 0.0, "end": 2.0, "regions": [
        {"name": "bg_media", "rect": {"x": 0, "y": 0, "w": 1080, "h": 1920}}]}]}
    with pytest.raises(ValueError):
        cta_rect_from_manifest(bare)


# --- the existing contract test (kept) ----------------------------------------------------------

def test_probe_result_carries_every_numeric_input_05b_needs():
    p = ProbeResult(integrated_lufs=-14.0, true_peak_dbtp=-1.4, silences=[(0.0, 0.1)],
                    black_spans=[], actual_s=30.0, projected_s=31.0,
                    cta_rect={"x": 120, "y": 900, "w": 600, "h": 200})
    assert p.integrated_lufs == -14.0 and p.cta_rect["w"] == 600
    assert isinstance(p.silences, list) and isinstance(p.black_spans, list)


# --- integration: real ffmpeg against tiny generated assets (CI skips this) ---------------------

def _sine(path, *, dur, freq=440, rate=48000):
    subprocess.run(
        ["ffmpeg", "-y", "-v", "error", "-f", "lavfi",
         "-i", f"sine=frequency={freq}:duration={dur}:sample_rate={rate}",
         "-c:a", "aac", str(path)], check=True)


def _tone_then_silence(path, *, rate=48000):
    # 1s of tone followed by 1s of true silence -> silencedetect must flag the back half.
    subprocess.run(
        ["ffmpeg", "-y", "-v", "error",
         "-f", "lavfi", "-i", f"sine=frequency=440:duration=1:sample_rate={rate}",
         "-f", "lavfi", "-i", f"anullsrc=duration=1:sample_rate={rate}",
         "-filter_complex", "[0][1]concat=n=2:v=0:a=1", str(path)], check=True)


def _black_then_white(path, *, size=128, rate=30):
    # 1s black then 1s white -> blackdetect must flag exactly the first second.
    subprocess.run(
        ["ffmpeg", "-y", "-v", "error",
         "-f", "lavfi", "-i", f"color=c=black:s={size}x{size}:d=1:r={rate}",
         "-f", "lavfi", "-i", f"color=c=white:s={size}x{size}:d=1:r={rate}",
         "-filter_complex", "[0][1]concat=n=2:v=1:a=0", "-pix_fmt", "yuv420p",
         str(path)], check=True)


@pytest.mark.integration
def test_probe_against_real_ffmpeg(tmp_path):
    import json

    music = tmp_path / "music.m4a"
    narration = tmp_path / "narration.m4a"
    render = tmp_path / "youtube.mp4"
    _sine(music, dur=2)
    _tone_then_silence(narration)
    _black_then_white(render)

    manifest = tmp_path / "render_manifest.json"
    manifest.write_text(json.dumps({
        "fps": 30,
        "scenes": [{"start": 0.0, "end": 2.0, "kind": "item", "regions": [
            {"name": "end_card", "rect": {"x": 90, "y": 1340, "w": 900, "h": 300}}]}],
    }))

    result = probe(tmp_path, narration=narration, music=music, render=render,
                   render_manifest=manifest)

    assert isinstance(result, ProbeResult)
    assert result.integrated_lufs < 0          # a real LUFS reading (negative)
    assert result.true_peak_dbtp < 0
    assert result.actual_s == pytest.approx(2.0, abs=0.2)
    assert result.projected_s == 2.0
    assert result.cta_rect == {"x": 90, "y": 1340, "w": 900, "h": 300}
    # the back half of the narration is true silence -> exactly one flagged span there
    assert len(result.silences) == 1
    s_start, s_end = result.silences[0]
    assert s_start == pytest.approx(1.0, abs=0.1) and s_end == pytest.approx(2.0, abs=0.1)
    # the first second of the render is black -> one black span starting at 0
    assert len(result.black_spans) == 1
    assert result.black_spans[0][0] == pytest.approx(0.0, abs=0.05)
