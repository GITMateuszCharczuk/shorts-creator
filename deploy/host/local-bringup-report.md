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
