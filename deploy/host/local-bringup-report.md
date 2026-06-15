# Local bring-up report — Windows RTX 5070 Ti box

> First on-box bring-up (2026-06-15). What was installed, what was validated, and what's
> still gated. Pairs with [soak-runbook.md](soak-runbook.md) (the DoD clock) and
> [oauth-production.md](oauth-production.md) (platform creds).

## Host
- **Windows 11** (build 26200), repo at `C:\Users\mateusz\Documents\GitHub\shorts-creator`.
- **GPU:** NVIDIA RTX 5070 Ti, 16 GB, driver 610.47 — CUDA inference confirmed working (Ollama).
- **Docker Desktop** engine 28.5.1; **node v25 + npm**; **kubectl** (Docker Desktop); **nvidia-smi**.

## Installed during bring-up
| Tool | Notes |
|---|---|
| **uv 0.11.21** | `C:\Users\mateusz\.local\bin` — NOT on default PATH; prepend it. Manages Python **3.12.13** (`.python-version`). The machine default `python` is 3.14 (wrong for this project). |
| Python deps | `uv sync` (jsonschema, pytest, ruff, numpy, pillow, scikit-image, soundfile, …). |
| **Ollama** + `qwen2.5:0.5b` | server `127.0.0.1:11434`; real `OllamaBackend.llm()` verified on GPU. |
| Remotion node layer | `npm ci` in `remotion/`. |

Still missing (install if needed): `ffmpeg`, `make`, `kind`, `kustomize` (use `kubectl kustomize`),
`argo`, `promtool`, `amtool`. There is **no real WSL2 dev distro** — only Docker Desktop's internal
VM. Use a Linux container for Linux runs (or install Ubuntu via `wsl --install -d Ubuntu`).

## Validated on-box ✅
- **ruff** clean; **bandit** no medium/high findings; **pip-audit** no known CVEs (610 deps).
- Fast suite in a **Linux container: 514 passed** (full CI parity); **offline soak** passed.
- Docker **CI image builds**; offline-DAG gate (4 passed) runs inside it.
- **Argo WorkflowTemplate** drift-clean; **kustomize** base + kind-local overlay both build.
- **Remotion** typechecks; real stills rendered via headless Chromium (`TextCard`, `DataVizSlot`).
- **Real GPU LLM** backend: `OllamaBackend.llm()` → text; `llm_json()` → parsed JSON.

## Known constraint: native Windows ≠ supported conductor runtime ⚠️
On **native-Windows Python** the fast suite is **498 / 13 failed** — all POSIX-only assumptions, not
bugs (`start_new_session`+`os.killpg/getpgid` process groups, `os.kill(pid,0)`, hardcoded `/data`
roots, symlink privilege). Per ADR 0015 ("Windows/**WSL2** box") the conductor runs in a Linux
runtime (WSL2 distro or container), where it is 514-green. Do **not** add native-Windows support
unless explicitly desired — it's out of the stated design.

## Still gated (the path to a real run)
- `shorts/run_batch.py::main()` and stage seams (`00a` fetch, `01a` stock, `01d`/`05x` ffmpeg
  frame ops, `03` WhisperX, `05b` ledger) are the sanctioned `NotImplementedError` host seams.
- Full GPU backend stack not yet installed: ComfyUI (image-gen), Kokoro (TTS), WhisperX (align),
  QwenVL (judge), CLIP/torch (relevance). Ollama (LLM) is the only one wired so far.
- YouTube/TikTok adapters need real OAuth (see oauth-production.md).
- k8s smoke needs `kind`+`argo`; the Makefile blocks the Docker-Desktop context for the host-GPU path.

## Update — deeper on-box validations (2026-06-15)
- **WSL2 Ubuntu 26.04** installed; the **full suite (514) + soak pass natively** in WSL2 (the
  conductor's intended Linux runtime — not just a container) with real ffmpeg 8.0.1.
- **Real GPU backends:** `OllamaBackend.llm()`/`llm_json()` and the **QwenVL judge**
  (`test_vlm_judge_live` against `qwen2.5-vl`) both pass on the RTX 5070 Ti. Models pulled:
  `qwen2.5:0.5b`, `qwen2.5vl:3b` (aliased `qwen2.5-vl`).
- **Conductor entrypoint:** `python -m shorts.run_batch --plan-only --config <plan.json>` runs and
  writes `batch.json` + per-video `job.json` + `video_ids.json` (+ `latest/`). The full nightly
  path still needs `_build_backends` → the integration stage-seams (render/align/frames) — the
  real bring-up; the offline DAG only runs in-process under test monkeypatching, not via the
  real subprocess conductor.
- **kind cluster (v0.32 / k8s v1.36):** the M7 base applies, all 8 Argo CRDs install, and the
  generated `shorts-batch` WorkflowTemplate + `shorts-nightly` CronWorkflow apply against the real
  Argo schema. Live-apply caught + fixed an invalid base placeholder (`host-gpu` Endpoints `0.0.0.0`
  → `192.0.2.1`). To reclaim resources: `kind delete cluster --name shorts`.

## Update — comprehensive testing & load tests (2026-06-15)
Things only doable on a real GPU/Docker/WSL box, run autonomously (no creds, no manual steps).

**Load & stress**
- **Conductor soak at scale:** `SOAK_BATCHES=3000` through the real `batch_flow` passed in **11.9 s,
  max RSS flat at 46 MB** — no leak, no wedge, ledger monotonic. (`make soak` default is 14.)
- **GPU LLM concurrency:** real Ollama, `qwen2.5:0.5b`, 24 calls/level → **4.4 req/s @ conc 1,
  10.9 @ 4, 11.9 @ 12** (p50 0.23 s; queueing is graceful, no errors). ffmpeg `ffprobe` 8.1.1.
- **Determinism stress:** the offline-DAG determinism tests (cache-hit-on-rerun, seed-change-is-a-
  miss) + sampling run **40×** in WSL2 → 40/40 identical, no flakiness.

**Coverage & integration**
- **Fast-suite coverage 89%** (`pytest-cov`, `shared/`+`stages/`+`shorts/`); the only sub-80% files
  are the integration-only ffmpeg/GPU branches (s01d 67 %, s05x 70 %, `visual/clip` 54 %).
- **Integration tests run on-box** (excluded from CI): ffmpeg frame seams (05x, 01d) in WSL2; the
  VLM judge; the exactly-once ledger recovery (TikTok + YouTube); `test_ollama_llm_live`.
- **Production-target LLM validated:** `qwen2.5:14b-instruct` (9 GB) pulled and runs on the 16 GB
  RTX 5070 Ti — `test_ollama_llm_live` green, warm inference ~0.7 s, deterministic output.

**Two real defects found & fixed on-box** (both invisible to CI, which skips integration tests):
1. **`sample_frames` `ZeroDivisionError` at `cap == 2`** — `step = (n-2) // (cap-2)` divides by zero
   whenever the caller asks for just the two endpoints. Found by **Hypothesis property fuzzing** of
   the "hook + end-card always survive the cap" contract; fixed with a `cap <= 2` guard + regression
   test (`test_cap_of_two_keeps_only_the_endpoints`). Latent today (05x uses the default `cap=8`).
2. **Stale `test_youtube_retry_uses_uploads_playlist_not_search`** — it injected a caller
   `idempotency_key` and matched the uploads-playlist fake on it, but the adapter derives the key
   **internally** (C1: "never trusted from caller metadata"), so recovery escalated to
   `UnresolvedPendingPost`. Fixed the test to key off the canonical derived value (and made the
   caller key deliberately different, so it now *proves* caller metadata is ignored).

> **Takeaway:** integration-marked tests never run in CI, so they bit-rot against refactors. Worth a
> periodic on-box `pytest -m integration` (with ffmpeg + Ollama present) as a drift-catcher.

## Update — GPU stack installed + 4 seams wired (2026-06-15)
Autonomous session. The full in-process GPU stack now installs + verifies on-box, and four host
seams are wired/fixed. See [gpu-stack-bringup.md](gpu-stack-bringup.md) for the reproducible install.

**GPU stack (in-process libs) installed + live-verified in WSL2** on the RTX 5070 Ti (Blackwell,
sm_120): torch **2.8.0+cu128** (CUDA-True, GPU matmul ok), open-clip 3.3.0, whisperx 3.8.6, kokoro
0.9.4, en_core_web_sm 3.8.0. Lives in a dedicated venv `/root/.venv-sc-linux` invoked **directly**
(not `uv run`, which would re-sync it away). The GPU-free fast suite stays CI-parity in a clean
`/root/.venv-sc-cifree` venv: **529 passed**.

**Seams wired (TDD, fast suite green, ruff clean):**
1. **`shared/safety/probe.py::probe()`** — real ffmpeg loudnorm/silencedetect/blackdetect + ffprobe
   duration + render_manifest CTA rect. 14 pure-parser unit tests (CI-safe, on captured ffmpeg
   output) + a live integration test (`test_probe_against_real_ffmpeg`).
2. **`stages/s03_subs::_align_to_script()`** — WhisperX 3.8.6 forced alignment (verified against the
   installed API, not invented); `test_whisperx_align_live` green (real wav2vec2, 18.7 s, CPU).
3. **`stages/s05_render` render_manifest ordering bug** — the primary cut's `render_manifest.json`
   was persisted BEFORE `inject_finishing`, so it lacked the `end_card` region that `probe()` (05b)
   and `s05x` keyframe sampling read on-box. Now persisted post-finishing; regression test added.
4. **`tests/test_clip.py::test_clip_ranker_scores_real_image`** — bit-rotted integration test
   (passed a never-created `chart.png` to `score()`); now writes a real PNG. CLIP scoring green live.

**On-box integration drift-catcher (GPU venv, `pytest -m integration`): 10 passed, 1 skipped, 7
env-gated** — the 7 are infra, not code: ComfyUI not installed (graph left unwired by design — never
invent it); Ollama/QwenVL `ConnectError` (WSL2→Windows-Ollama NAT; both pass Windows-native); 2× k8s
smoke (no kind cluster); Remotion compositor + throughput_gate (no Node layer in WSL2 / no prior
`timing.jsonl`).

**Remaining for a real nightly run:** ComfyUI service + verified Flux/LTX/restore graphs;
Node/Remotion in the WSL2 runtime; Ollama reachable from WSL2 (NAT→mirrored or bind 0.0.0.0);
`_build_backends` wiring; YouTube/TikTok OAuth (creds — see oauth-production.md).
