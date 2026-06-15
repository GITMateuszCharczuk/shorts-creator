# Next-session handoff — shorts-creator (for the agent, on-box)

> Written 2026-06-15 by the cloud session that finished the PoC + CI hardening + format wiring, and
> triaged the open PRs. Read this FIRST when teleported onto the host box, then
> `deploy/host/local-bringup-report.md` (the last on-box session's findings) and
> `deploy/host/soak-runbook.md` (the DoD clock). CLAUDE.md + the 18 ADRs in `docs/decisions/` are
> the source of truth for every design decision.

## 0. TL;DR — where things stand
- `main` has the full **M0–M7 PoC + CI supply-chain hardening + all 8 formats wired through render +
  the first on-box bring-up fixes**. Fast suite **514 green**, `ruff` clean, offline soak green;
  Argo template drift-clean; kustomize base + kind-local overlay apply against a real cluster.
- **Code-complete ≠ DoD-met.** The DoD is wall-clock-gated (~5–7 weeks unattended soak). The path to
  a real nightly run is the on-box seam wiring + GPU stack below — not more cloud work.

## 1. PR ledger — all currently triaged (2026-06-15)
Nothing is left open as of writing. For history / if reopened:
- **Merged:** #4–#7 (the M0–M7 stack), #10 (CI hardening → closed #8/#9), #13 (all-8-formats +
  Dependabot), **#17 (first on-box bring-up: real `_frame_mean`/frame-ops wiring, `sample_frames`
  cap≤2 fix, k8s Endpoints `0.0.0.0`→`192.0.2.1`, npm Dependabot + Remotion advisory clear,
  bring-up report)**, **#14 (actions → checkout v6.0.3 / setup-uv v8.2.0, SHA-pins preserved)**,
  **#16 (pytest 9.1.0 + ruff + setuptools — suite stays 514-green under the pytest breaking bump)**.
- **Closed unmerged:** **#15** (Docker base python 3.12→3.14) — rejected; the project pins 3.12. A
  Dependabot `ignore` (docker `python` major+minor) was added so it won't reopen.
- **Auto-merge:** none armed. The repo setting is ON, but every merge was a direct merge after
  CI + CodeRabbit were green. For future Dependabot PRs: actions/uv/npm bumps are safe to merge once
  their CI is green (CI exercises the bumped versions); never blind-merge a Docker `python` line bump.

## 2. The real bring-up — wire the remaining `NotImplementedError` seams
Intentional host-only boundaries (CLAUDE.md "sanctioned seams"); pure collaborators are unit-tested.
**#17 already wired** s01d `_frame_mean` and s05x frame count/extract (ffmpeg/ffprobe). The
**2026-06-15 autonomous session** then wired `shared/safety/probe.py::probe()` (real ffmpeg
loudnorm/silence/black), `s03` `_align_to_script` (WhisperX 3.8.6, verified live), fixed the
`s05_render` render_manifest persist-before-finishing bug, and **installed + live-verified the full
in-process GPU stack** (torch cu128 / CLIP / WhisperX / Kokoro) — see
[gpu-stack-bringup.md](gpu-stack-bringup.md). Still open for a real nightly run:
- `shorts/run_batch.py::main()` + `_build_backends` (entrypoint; `--plan-only` works on-box already).
- `shorts/stage.py` real-backend wiring (CI uses `backends=fake`).
- Stage seams: `s00a` research fetch (needs AV/FRED keys), `s01a` stock client + `shared/visual/
  stock.py` provider HTTP (needs Pexels/etc. keys), `s05b` `_recent_ledger` novelty window,
  `shared/adapters/real.py` ComfyUI `_build_graph` + `_await_output` (author against a LIVE ComfyUI —
  never invent the graph JSON).
- **GPU stack:** in-process libs (CLIP/WhisperX/Kokoro) ✅ installed + live-green; Ollama (LLM) ✅ and
  QwenVL (judge) ✅ proven. Still need **ComfyUI** (image/video gen, a host HTTP service + Flux/LTX
  models) and the **Node/Remotion** layer installed in the WSL2 runtime (currently Windows-only).
- **Ollama from WSL2:** NAT blocks 127.0.0.1; switch WSL2 to mirrored networking or bind Ollama
  `0.0.0.0` so the conductor (WSL2) can reach it (gpu-stack-bringup.md §6).
- **OAuth:** YouTube + TikTok real creds — `deploy/host/oauth-production.md`. Honor soak-runbook §2g
  (re-verify platform API contracts against LIVE docs; never invent API fields) before the first post.
- **`obs-up`** Makefile target is a deliberate fail-fast stub until the host obs stack is wired.

## 3. Guardrails (don't relearn these the hard way)
- **Linux runtime only.** The conductor runs in WSL2/container (ADR 0015). Native-Windows is ~13
  POSIX-only failures by design — do **not** add native-Windows support unless explicitly asked.
- **Account-safety is irreversible:** exactly-once posting, private-first ramp, YMYL disclaimer,
  no invented API fields. Re-read CLAUDE.md "Account-safety" before touching distribution.
- **Determinism / content-addressed cache / schemas-as-contracts / manifests-as-DAG** invariants are
  enforced by drift-catcher tests — fix the source, never the test.
- Integration-marked tests never run in CI → they bit-rot. Run `pytest -m integration` on-box
  (ffmpeg + Ollama + QwenVL present) periodically as a drift-catcher (per #17's takeaway — it found
  2 real defects that way).

## 4. Housekeeping
- Stale merged local branches can be pruned: `monetization-thesis-parked*`, `loving-wozniak-qXvdj`,
  `wire-formats-render`, `review-skill-and-audit`, `architecture-review-corpus-update`,
  `local-bringup`.
- Arrival health check: `uv sync && uv run ruff check . && uv run pytest -q -m "not integration and not soak"`
  (expect 514), then `make soak`. On a GPU box also `pytest -m integration`.
