import json
import shutil
import subprocess
from pathlib import Path

from shared.ctx import StageContext, StageResult
from shared.layout.encode import build_nvenc_cmd
from shared.layout.finishing import assert_cut_rate, build_thumb_cmd, inject_finishing
from shared.layout.remotion import render_manifest_to_frames
from shared.layout.resolve import resolve
from shared.layout.schema_load import load_layout
from shared.stage import StageManifest, stage


def platform_delta(manifest: dict, platform: str) -> dict:
    m = json.loads(json.dumps(manifest))  # deep copy
    verb = {"youtube": "Subscribe", "tiktok": "Follow"}.get(platform, "Follow")
    m.setdefault("cta", {})["verb"] = verb
    for scene in m.get("scenes", []):                  # retarget the injected CTABump verb (D10)
        for r in scene.get("regions", []):
            if r.get("name") == "cta_bump":
                r["primitive"].setdefault("params", {})["verb"] = verb
    return m


def _encode(*, frames_glob: str, audio: Path, fps: int, out: Path) -> None:
    r = subprocess.run(
        build_nvenc_cmd(frames_glob=frames_glob, audio=audio, fps=fps, out=out),
        capture_output=True, text=True)
    if r.returncode != 0:
        # surface the ffmpeg stderr tail — a bare CalledProcessError gives the conductor nothing
        raise RuntimeError(f"nvenc encode failed (exit {r.returncode}):\n{r.stderr[-2000:]}")


def _thumbnail(render: Path, out: Path) -> None:
    # the cover IS frame 1 of the primary cut (ADR 0005 D3) — grabbed, not designed twice
    r = subprocess.run(build_thumb_cmd(render=str(render), out=str(out)),
                       capture_output=True, text=True)
    if r.returncode != 0:
        # surface the ffmpeg stderr tail — a bare CalledProcessError gives the conductor nothing
        raise RuntimeError(f"thumbnail grab failed (exit {r.returncode}):\n{r.stderr[-2000:]}")


@stage(StageManifest(id="05", inputs=["script", "assets", "scenes_viz", "captions",
                                      "word_timings", "music", "data"],
                     outputs=["render", "thumbnail"], compute="cpu"))
def run(ctx: StageContext) -> StageResult:
    script = json.loads(ctx.read_input("script").read_text())
    layout = load_layout(ctx.run_dir / f"formats/{script['format']}/layout.json")
    words = json.loads(ctx.read_input("word_timings").read_text())  # declared input (no bypass)
    assets = json.loads(ctx.read_input("assets").read_text())
    # H8: the data-viz lane (01e) reaches the renderer here — its per-beat charts fold into the
    # DataVizSlot regions, the parallel of the MediaZone lane's `assets` join (resolve() viz=).
    # The lane is OPTIONAL: a slice that ran no 01e (the M1 harness) leaves scenes_viz unwired —
    # then there are simply no charts to fold (empty viz), not a hard error.
    viz: dict[int, dict] = {}
    if "scenes_viz" in ctx.input_paths:
        scenes_viz = json.loads(ctx.read_input("scenes_viz").read_text())
        viz = {c["beat"]: c["spec"] for c in scenes_viz.get("charts", [])}  # beat -> CHART spec
    brand_kit = json.loads(
        (ctx.run_dir / ctx.config.get("brand_kit", "brand_kit.json")).read_text())
    beat_data = {"beats": _beats_from_script(script)}  # the typed per-beat data 00b emitted
    media = {i: s["clip_path"] for i, s in enumerate(assets["scenes"])}  # beat -> CHOSEN asset
    if len(media) < len(beat_data["beats"]):
        # an asset under-delivery renders the brand-dark fallback — visible in QC, but log it
        ctx.log.warning("fewer assets than beats", assets=len(media),
                        beats=len(beat_data["beats"]))
    out = ctx.write_output("render")                   # primary cut: renders/youtube.mp4
    primary = None
    for plat in ctx.job.get("platform_targets", ["youtube"]):   # a REAL cut per platform target
        manifest = resolve(layout=layout, beat_data=beat_data, brand_kit=brand_kit,
                           timings=_scene_spans(words, beat_data), seed=ctx.seed,
                           safe_rect=_safe_rect(plat, ctx.config),   # per-platform reflow (D4)
                           media=media, words=words, viz=viz)
        cut = out if plat == "youtube" else out.parent / f"{plat}.mp4"
        manifest = platform_delta(manifest, plat)
        # render finishing (ADR 0005 D4 / 0006 D5/D8): end-card overlay + loop bridge, then the
        # cut-rate guard — a slideshow-paced manifest must fail loudly, not render.
        manifest = inject_finishing(manifest, brand_kit=brand_kit, seed=ctx.seed, platform=plat)
        if primary is None:
            # persist the PRIMARY cut's FINISHED manifest — exactly what gets rendered below —
            # for the downstream consumers: 05x keyframe sampling (compares frames against what was
            # really rendered) and 05b's probe() (needs inject_finishing's end_card region). The
            # per-platform workdir copy is rmtree'd right after encode. Atomic temp+rename so a
            # crash mid-write never leaves 05x/05b a partial manifest (ADR 0003 D6 durability).
            manifest_path = ctx.run_dir / "render_manifest.json"
            manifest_tmp = manifest_path.with_suffix(".json.tmp")
            manifest_tmp.write_text(json.dumps(manifest, sort_keys=True))
            manifest_tmp.replace(manifest_path)
        assert_cut_rate(manifest)
        workdir = out.parent / plat
        frames = render_manifest_to_frames(manifest, workdir)
        _encode(frames_glob=str(frames[0].parent / "%05d.png"),
                audio=ctx.read_input("music"),   # the 04 duck+loudnorm MIX
                fps=30, out=cut)
        shutil.rmtree(workdir)    # frames are ~10 GB/cut — delete immediately after encode
        if primary is None:       # the PRIMARY cut's hook frame is the cover (ADR 0005 D3)
            _thumbnail(cut, ctx.write_output("thumbnail"))
        primary = primary or cut
        ctx.log.info("cut rendered", scenes=len(manifest["scenes"]), platform=plat)
    return StageResult(outputs={"render": primary, "thumbnail": ctx.write_output("thumbnail")})


def _beats_from_script(script: dict) -> list[dict]:
    ld = script["layout_data"]
    kind = ld["kind"]
    builder = _BEAT_BUILDERS.get(kind)
    if builder is None:
        # A format with a layout.json but no beat builder would mis-render; fail loud.
        raise ValueError(f"_beats_from_script: no beat builder for layout_data kind {kind!r}")
    return builder(ld)


# Each builder turns the format's typed layout_data into the per-scene beat sequence resolve()
# consumes. Rule (ADR 0007a §7b): a beat must carry every bind-root any APPLICABLE region reads —
# including the format's bg_media query, which most layouts bind to the lead beat's field across
# every content beat. So the "lead" object (concept/claim/event/setup/stat) rides every beat of
# that format, mirroring how head_to_head threads side_a/side_b through round AND verdict.

def _ranked_list_beats(ld: dict) -> list[dict]:
    return [{"kind": "item", "item": it} for it in ld["items"]]


def _head_to_head_beats(ld: dict) -> list[dict]:
    # one "round" beat per round (sides + that round's metrics), then a "verdict" beat — so the
    # beat_pattern arc is real and vs_badge/stat_bars (on:[round]) and verdict (on:[verdict])
    # render on their own beats (ADR 0007a §7b).
    sides = {"side_a": ld["side_a"], "side_b": ld["side_b"]}
    beats = [{"kind": "round", "round": rnd, **sides} for rnd in ld["round"]]
    beats.append({"kind": "verdict", "verdict": ld["verdict"], **sides})
    return beats


def _explainer_beats(ld: dict) -> list[dict]:
    lead = {"concept": ld["concept"]}              # bg_media binds concept.title across all beats
    beats = [{"kind": "concept", **lead}]
    beats += [{"kind": "step", "step": s, **lead} for s in ld["steps"]]
    beats.append({"kind": "takeaway", "takeaway": ld["takeaway"], **lead})
    return beats


def _myth_buster_beats(ld: dict) -> list[dict]:
    lead = {"claim": ld["claim"]}                  # bg_media binds claim.text on [claim, truth]
    return [
        {"kind": "claim", **lead},
        {"kind": "truth", "truth": ld["truth"], "why_wrong": ld["why_wrong"], **lead},
    ]


def _news_reaction_beats(ld: dict) -> list[dict]:
    lead = {"event": ld["event"]}                  # bg_media binds event.headline across all beats
    beats = [{"kind": "event", **lead}]
    # the implication region binds implications.0.text, so each implication beat surfaces its OWN
    # entry at index 0 (one scene per implication).
    beats += [{"kind": "implication", "implications": [impl], **lead}
              for impl in ld["implications"]]
    beats.append({"kind": "takeaway", "takeaway": ld["takeaway"], **lead})
    return beats


def _cautionary_tale_beats(ld: dict) -> list[dict]:
    lead = {"setup": ld["setup"]}                  # bg_media binds setup.text across all beats
    return [
        {"kind": "setup", **lead},
        {"kind": "mistake", "mistake": ld["mistake"], **lead},
        {"kind": "cost", "cost": ld["cost"], **lead},
        {"kind": "lesson", "lesson": ld["lesson"], **lead},
    ]


def _how_to_steps_beats(ld: dict) -> list[dict]:
    # every region binds the per-step object (step.n/title/body) — each step beat is self-contained.
    return [{"kind": "step", "step": s} for s in ld["steps"]]


def _surprising_stat_beats(ld: dict) -> list[dict]:
    lead = {"stat": ld["stat"]}                    # bg_media binds stat.value across all beats
    return [
        {"kind": "stat", **lead},
        {"kind": "unpack", "unpack": ld["unpack"], **lead},
        {"kind": "so_what", "so_what": ld["so_what"], **lead},
    ]


_BEAT_BUILDERS = {
    "ranked_list": _ranked_list_beats,
    "head_to_head": _head_to_head_beats,
    "explainer": _explainer_beats,
    "myth_buster": _myth_buster_beats,
    "news_reaction": _news_reaction_beats,
    "cautionary_tale": _cautionary_tale_beats,
    "how_to_steps": _how_to_steps_beats,
    "surprising_stat": _surprising_stat_beats,
}


def _scene_spans(words: list[dict], beat_data: dict) -> list[dict]:
    # word-timed cuts (ADR 0007a §2): partition words into n contiguous groups; each scene
    # spans its group's first->last word — NOT a flat division.
    n = len(beat_data["beats"])
    if n == 0:
        return []   # resolve() pairs beats with timings; zero beats -> zero spans (no crash)
    k, m = divmod(len(words), n)
    spans, idx = [], 0
    for s in range(n):
        size = k + (1 if s < m else 0)
        grp = words[idx:idx + size]
        idx += size
        spans.append({"start": grp[0]["start"], "end": grp[-1]["end"]} if grp
                     else {"start": 0.0, "end": 0.0})
    return spans


def _safe_rect(platform: str, config: dict) -> dict:
    # per-platform safe insets reflow the SAME layout (the load-bearing per-platform delta).
    insets = {"youtube": {"top": 0.06, "bottom": 0.10}, "tiktok": {"top": 0.08, "bottom": 0.16}}
    p = insets.get(platform, {"top": 0.06, "bottom": 0.12})
    return {"x": 0, "y": int(1920 * p["top"]), "w": 1080,
            "h": int(1920 * (1 - p["top"] - p["bottom"]))}
