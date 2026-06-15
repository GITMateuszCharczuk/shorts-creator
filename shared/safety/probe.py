import json
import subprocess
from dataclasses import dataclass
from pathlib import Path

# Probe-level ffmpeg DETECTION knobs (NOT the 05b pass/fail windows — those live in
# SafetyThresholds). These set how sensitively the filters FLAG candidate defects; the gate
# checks then decide whether a flagged span actually fails. The detection floor MUST stay below
# the smallest gate window it feeds, or the gate passes blind on a span it can't see:
#   - silencedetect: -35 dBFS noise floor, >=0.2 s minimum run. This floor must be < the tightest
#     SafetyThresholds.max_hook_silence_s (default 0.4 s) — a 0.4-0.5 s hook silence logically
#     fails hook_dead_air_ok but a coarser floor would never report it. 0.2 s still skips normal
#     inter-word gaps; every flagged span is judged by hook_dead_air_ok against the config window.
#   - blackdetect: pic_th 0.98 (>=98% of pixels below the luma threshold) over >=0.10 s (< the
#     0.25 s max_black_run_s window) — flags true black frames; black_run_ok judges the duration.
_SILENCE_NOISE_DB = -35.0
_SILENCE_MIN_DUR_S = 0.2
_BLACK_MIN_DUR_S = 0.10
_BLACK_PIC_TH = 0.98

# A generous per-probe ceiling — a short clip's loudnorm/blackdetect pass is seconds, but the
# render can be a minute of HD; fail loud rather than hang the conductor on a wedged ffmpeg.
_FFMPEG_TIMEOUT_S = 600


@dataclass(frozen=True)
class ProbeResult:
    """The 05b measurement contract. Field names match the check signatures exactly so the
    integration probe (ffprobe/loudnorm/luma + render_manifest read) can't silently drift."""
    integrated_lufs: float           # ffmpeg -af loudnorm=print_format=json (input_i)
    true_peak_dbtp: float            # loudnorm input_tp
    silences: list                   # ffmpeg silencedetect -> [(start_s, end_s)]
    black_spans: list                # ffprobe/blackdetect -> [(start_s, end_s)] (luma < 16/255)
    actual_s: float                  # ffprobe format.duration of renders/youtube.mp4
    projected_s: float               # script's projected runtime (sum of segment durations)
    cta_rect: dict                   # the end_card region from render_manifest.json (x,y,w,h)


def parse_loudnorm(stderr: str) -> tuple[float, float]:
    """Pull (integrated_lufs, true_peak_dbtp) from the trailing JSON block loudnorm prints to
    stderr (input_i / input_tp). The block is the LAST '{...}' loudnorm emits; everything around
    it is ffmpeg banner/progress noise, so we slice on the final braces rather than line-parse."""
    start = stderr.rfind("{")
    end = stderr.rfind("}")
    if start == -1 or end == -1 or end < start:
        raise ValueError("loudnorm: no JSON block in ffmpeg stderr")
    block = json.loads(stderr[start:end + 1])
    return float(block["input_i"]), float(block["input_tp"])


def parse_silences(stderr: str, *, clip_duration_s: float) -> list[tuple[float, float]]:
    """Pair silencedetect's `silence_start`/`silence_end` lines into [(start, end)] spans. A
    trailing `silence_start` with no matching `silence_end` (silence that runs to EOF) closes at
    the clip duration — ffmpeg simply stops emitting the end line at that point."""
    spans: list[tuple[float, float]] = []
    pending_start: float | None = None
    for line in stderr.splitlines():
        if "silence_start:" in line:
            pending_start = float(line.split("silence_start:")[1].strip())
        elif "silence_end:" in line and pending_start is not None:
            end = float(line.split("silence_end:")[1].split("|")[0].strip())
            spans.append((pending_start, end))
            pending_start = None
    if pending_start is not None:                 # silence ran to the end of the clip
        spans.append((pending_start, clip_duration_s))
    return spans


def parse_black_spans(stderr: str) -> list[tuple[float, float]]:
    """Pull blackdetect's `black_start:<n> black_end:<n>` pairs into [(start, end)] spans. Unlike
    silencedetect, blackdetect emits both bounds on ONE line, colon-joined with no space."""
    spans: list[tuple[float, float]] = []
    for line in stderr.splitlines():
        if "black_start:" not in line or "black_end:" not in line:
            continue
        toks = line.replace("black_start:", " black_start ").replace(
            "black_end:", " black_end ").split()
        start = float(toks[toks.index("black_start") + 1])
        end = float(toks[toks.index("black_end") + 1])
        spans.append((start, end))
    return spans


def parse_duration(ffprobe_stdout: str) -> float:
    """format.duration from `ffprobe -print_format json -show_format`."""
    return float(json.loads(ffprobe_stdout)["format"]["duration"])


def projected_from_manifest(manifest: dict) -> float:
    """The script's projected runtime = the end of the last scene. resolve() lays scenes out as
    contiguous word-timed spans (start->end), so the final scene's `end` IS the sum of segment
    durations — no wall-clock, a pure function of the manifest."""
    scenes = manifest.get("scenes", [])
    if not scenes:
        return 0.0
    return float(max(s["end"] for s in scenes))


def cta_rect_from_manifest(manifest: dict) -> dict:
    """The end-card CTA region rect from the render manifest (the region inject_finishing overlays
    on the final beat, name == 'end_card', carrying its x/y/w/h `rect`). Fail loud if absent —
    a manifest with no CTA means the safe-zone check has nothing to measure (a real defect, not a
    pass)."""
    for scene in manifest.get("scenes", []):
        for region in scene.get("regions", []):
            if region.get("name") == "end_card":
                return region["rect"]
    raise ValueError("render_manifest has no 'end_card' region — cannot measure CTA safe zone")


def _run(args: list[str]) -> subprocess.CompletedProcess:
    # Same idiom as s01d/s05's ffmpeg seams: explicit args list (never shell=True), capture both
    # streams as text, check=True so a non-zero exit surfaces as CalledProcessError to the stage.
    return subprocess.run(args, capture_output=True, text=True, check=True,
                          timeout=_FFMPEG_TIMEOUT_S)


def probe(run_dir: Path, *, narration, music, render, render_manifest) -> ProbeResult:
    """Measure the finished cut for 05b: loudnorm on the music MIX, silencedetect on the
    narration, blackdetect + duration on the render, and read projected runtime + the CTA rect
    from the render manifest. A pure function of its file inputs (no wall-clock, no globals)."""
    music, narration, render = Path(music), Path(narration), Path(render)
    manifest = json.loads(Path(render_manifest).read_text())

    loud = _run(["ffmpeg", "-hide_banner", "-i", str(music),
                 "-af", "loudnorm=print_format=json", "-f", "null", "-"])
    integrated_lufs, true_peak_dbtp = parse_loudnorm(loud.stderr)

    actual_s = parse_duration(_run(
        ["ffprobe", "-v", "quiet", "-print_format", "json", "-show_format",
         str(render)]).stdout)

    narr_dur = parse_duration(_run(
        ["ffprobe", "-v", "quiet", "-print_format", "json", "-show_format",
         str(narration)]).stdout)
    sil = _run(["ffmpeg", "-hide_banner", "-i", str(narration), "-af",
                f"silencedetect=noise={_SILENCE_NOISE_DB}dB:d={_SILENCE_MIN_DUR_S}",
                "-f", "null", "-"])
    silences = parse_silences(sil.stderr, clip_duration_s=narr_dur)

    blk = _run(["ffmpeg", "-hide_banner", "-i", str(render), "-vf",
                f"blackdetect=d={_BLACK_MIN_DUR_S}:pic_th={_BLACK_PIC_TH}",
                "-f", "null", "-"])
    black_spans = parse_black_spans(blk.stderr)

    return ProbeResult(
        integrated_lufs=integrated_lufs, true_peak_dbtp=true_peak_dbtp,
        silences=silences, black_spans=black_spans, actual_s=actual_s,
        projected_s=projected_from_manifest(manifest),
        cta_rect=cta_rect_from_manifest(manifest))
