import json
import subprocess
from pathlib import Path

from shared.ctx import StageContext, StageResult
from shared.qc.sampling import sample_frames
from shared.schema import SchemaRegistry
from shared.stage import StageManifest, stage

_REG = SchemaRegistry()


@stage(StageManifest(id="05x", inputs=["render", "script"], outputs=["vision"],
                     compute="gpu", capability="vlm_judge"))
def run(ctx: StageContext) -> StageResult:
    script = json.loads(ctx.read_input("script").read_text())
    manifest = json.loads((ctx.run_dir / "render_manifest.json").read_text())
    total = _frame_count(ctx.read_input("render"))            # ffprobe, integration
    indices = sample_frames(manifest, total)
    frame_paths = _extract_frames(ctx.read_input("render"), indices)   # integration
    judgment = ctx.backend("vlm_judge").vlm_judge(frame_paths, script)

    def _kind(i: int) -> str:                # 05b (M5) needs the hook/end-card distinction
        return "hook" if i == 0 else "end_card" if i == total - 1 else "beat"

    vision = {"schema_version": "1.0.0",
              "keyframes": [{"frame_id": str(idx), "kind": _kind(idx), "observations": []}
                            for idx in indices],
              "judgment": {"visual_scores": judgment.scores,                  # coherence, pacing
                           "observations": list(judgment.observations)}}      # ADR 0016 D5
    _REG.validate("vision", vision)   # boundary validation (Ch.5); judgment keys pinned in schema
    out = ctx.write_output("vision")
    out.write_text(json.dumps(vision))
    ctx.log.info("vision pass complete", frames=len(frame_paths))
    return StageResult(outputs={"vision": out})


def _frame_count(render) -> int:
    """Total decoded frames in the render (ffprobe, integration). -count_frames decodes the whole
    stream so the count is exact (nb_frames is often N/A for VFR/streamed mp4) — 05x renders are a
    few seconds, so the cost is trivial and correctness matters (sample_frames keys off it)."""
    out = subprocess.run(
        ["ffprobe", "-v", "error", "-select_streams", "v:0", "-count_frames",
         "-show_entries", "stream=nb_read_frames", "-of", "default=nokey=1:noprint_wrappers=1",
         str(render)],
        capture_output=True, text=True, check=True)
    return int(out.stdout.strip())


def _extract_frames(render, indices) -> list[Path]:
    """Extract one PNG per sampled frame index (ffmpeg, integration). Frames land in a `qc_frames/`
    sibling of the render and are named by their ORIGINAL index so the caller's keyframe records
    line up; returns the paths in `indices` order. A few frames per video — per-frame select keeps
    the naming deterministic and the code obvious."""
    render = Path(render)
    frames_dir = render.parent / "qc_frames"
    frames_dir.mkdir(parents=True, exist_ok=True)
    paths: list[Path] = []
    for idx in indices:
        out = frames_dir / f"{int(idx):05d}.png"
        subprocess.run(
            ["ffmpeg", "-y", "-v", "error", "-i", str(render),
             "-vf", f"select=eq(n\\,{int(idx)})", "-vframes", "1", str(out)],
            check=True)
        paths.append(out)
    return paths
