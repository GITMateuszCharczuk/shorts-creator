# Operator checklist — bringing shorts-creator live on your box

> **Audience: you (the human operator), on the Windows 11 + RTX 5070 Ti host.** Step-by-step with
> commands and links for the parts an agent **cannot** do for you — installs, GPU models, API keys,
> OAuth, networking, and the multi-week soak. Pairs with `next-session-handoff.md` (agent orientation),
> `gpu-stack-bringup.md` (what's already installed/verified), `oauth-production.md` (creds detail),
> and `soak-runbook.md` (the Definition-of-Done clock).
>
> Legend:  👤 = you do it (human/credentials/hardware)   🤖 = ask the agent to wire the code
>
> **Golden rule:** the conductor runs in **Linux (WSL2)**, never native Windows (ADR 0015). Run every
> command below inside your WSL2 Ubuntu shell unless it says "(Windows)".

---

## 0. Status — what's already done (don't redo)
- ✅ Code: M0–M7 + all 8 formats; 534 tests green; offline soak green; CI hardened.
- ✅ On-box wired already: ffmpeg frame ops (s01d/s05x), audio probe (s05b), WhisperX align (s03),
  novelty ledger (s05b), the in-process GPU libs (torch cu128 / CLIP / WhisperX / Kokoro),
  Ollama LLM + QwenVL judge.
- ⏳ Remaining = this checklist: ComfyUI + models, Node/Remotion in WSL2, Ollama↔WSL2 networking,
  API keys + OAuth, the conductor entrypoint wiring (🤖), then the soak.

---

## 1. 👤 Toolchain in WSL2 (one-time)
```bash
# (Windows PowerShell, admin) install the Linux runtime if not present:
wsl --install -d Ubuntu                       # https://learn.microsoft.com/windows/wsl/install

# (inside WSL2 Ubuntu) clone + system deps
sudo apt update && sudo apt install -y ffmpeg make build-essential
git clone https://github.com/GITMateuszCharczuk/shorts-creator.git
cd shorts-creator

# uv (pins Python 3.12 from .python-version)   https://docs.astral.sh/uv/
curl -LsSf https://astral.sh/uv/install.sh | sh && exec $SHELL
uv sync

# Node 20+ for the Remotion render layer        https://nodejs.org  (or nvm)
sudo apt install -y nodejs npm        # or: nvm install 20
cd remotion && npm ci && cd ..
```
Optional (only for the k8s/Argo profile, ADR 0015a): `kind`, `kubectl`, `argo`, `kustomize`,
`promtool`, `amtool`. Skip unless you're running Variant B.

## 2. 👤 GPU model plane
**LLM + judge (Ollama)** — https://ollama.com/download
```bash
ollama serve &                  # or run the Windows Ollama app
ollama pull qwen2.5:14b-instruct   # production LLM (≈9 GB, fits 16 GB)
ollama pull qwen2.5vl:3b           # vision judge;  alias it as qwen2.5-vl if your config expects that
```
**Image/video gen (ComfyUI)** — https://github.com/comfyanonymous/ComfyUI
- Install ComfyUI as a host HTTP service, then download the model weights the pipeline expects:
  **FLUX** (https://huggingface.co/black-forest-labs), **LTX-Video**
  (https://huggingface.co/Lightricks/LTX-Video), plus ESRGAN / RIFE / GFPGAN for finishing.
- The repo's `make host-comfyui-up` is meant to start ComfyUI + ensure those graphs/models; it's a
  fail-fast stub until 🤖 wires `shared/adapters/real.py` (`_build_graph`/`_await_output`) against
  your live ComfyUI. **Do not let the agent invent the workflow JSON — author it against the running
  instance.**

## 3. 👤 Networking — let the WSL2 conductor reach Ollama on Windows
WSL2 NAT blocks `127.0.0.1` to the Windows host. Pick one (see `gpu-stack-bringup.md` §6):
- **Mirrored networking (simplest):** create `C:\Users\<you>\.wslconfig` with:
  ```ini
  [wsl2]
  networkingMode=mirrored
  ```
  then `wsl --shutdown` (Windows) and reopen. https://learn.microsoft.com/windows/wsl/networking
- **or** bind Ollama to all interfaces: set `OLLAMA_HOST=0.0.0.0` on the Windows Ollama service.
Verify from WSL2: `curl http://localhost:11434/api/tags` returns JSON.

## 4. 👤 Secrets & API keys
Real values live in a **host vault env-file** (never committed). The stable key names are in
`deploy/k8s/base/secrets.template.yaml`. Create `~/shorts-vault.env` (chmod 600) with:
```bash
# Research data API (preflight data_api_budget_gate; AV_DAILY_LIMIT bounds calls)
ALPHA_VANTAGE_API_KEY=...      # https://www.alphavantage.co/support/#api-key
# YouTube Data API v3 — OAuth (scope youtube.upload). See deploy/host/oauth-production.md
YOUTUBE_CLIENT_ID=...          # https://console.cloud.google.com  (enable YouTube Data API v3)
YOUTUBE_CLIENT_SECRET=...
YOUTUBE_REFRESH_TOKEN=...
# TikTok Content Posting API. See oauth-production.md
TIKTOK_CLIENT_KEY=...          # https://developers.tiktok.com
TIKTOK_CLIENT_SECRET=...
TIKTOK_REFRESH_TOKEN=...
# (when 01a/stock.py is wired) a stock-provider key, e.g. Pexels  https://www.pexels.com/api/
```
- **Music:** only verified-licensed tracks (YouTube Audio Library). Never assume "royalty-free" is
  strike-safe; don't reuse YouTube clearance on TikTok (CLAUDE.md).
- **k8s profile only:** `make k8s-secrets VAULT=~/shorts-vault.env` turns the env-file into the
  `shorts-secrets` Secret.
- **§2g before the first real post:** re-verify the platform API fields against LIVE docs
  (YouTube synthetic-media flag, `videos.insert` quota cost, TikTok `aigc_content`) — the project
  never invents API fields. See `soak-runbook.md` §2g.

## 5. Health check (👤 run; 🤖 fixes if red)
```bash
uv sync && uv run ruff check . && uv run pytest -q -m "not integration and not soak"   # expect 534
make soak                                  # offline stability over the real batch_flow
DATA_ROOT=$PWD/data uv run pytest -q -m integration   # on-box drift-catcher (needs ffmpeg+Ollama+QwenVL)
```

## 6. The path to a real run (after 1–5 + 🤖 entrypoint wiring)
1. 🤖 **Wire the conductor entrypoint:** `shorts/run_batch.py::main()` + `_build_backends`,
   `shorts/stage.py` real-backend selection, and the `s00a`/`s01a`/`stock.py`/ComfyUI seams.
   (Today `python -m shorts.run_batch --plan-only --config <plan.json>` already plans; the nightly
   path needs these.)
2. 👤 **Dry-run (posts nothing):** `make dry-run` — produces real artifacts, no publish.
3. 👤 **Bring the GPU plane up + verify wiring:** `make host-up` then `make wire`.
4. 👤 **First real trigger, private-first:** `make trigger`. Videos are held for human approval;
   release via `make review`. TikTok stays `SELF_ONLY` until `tiktok.audit_cleared`.
5. 👤 **The soak (the DoD clock, ~5–7 weeks):** enable the WSL2 systemd timer + Windows power/active-
   hours settings, then follow `soak-runbook.md` §3–§7 (daily acceptance log, weekly `make audit` /
   `make calibrate`, exit criteria + evidence bundle).

## 7. 👤 One open PR right now
- **#18** Dependabot `remotion` npm bump (4 updates). CI does **not** build the Node layer, so:
  `cd remotion && npm ci && npm run typecheck` (+ render a still) → if green, merge it; else close.

## 8. Quick reference
| Need | Command |
|------|---------|
| Install/sync deps | `uv sync` |
| Fast suite (expect 534) | `uv run pytest -q -m "not integration and not soak"` |
| Offline soak | `make soak` |
| On-box integration drift-catcher | `uv run pytest -q -m integration` |
| Start GPU plane | `make host-up` (`host-comfyui-up` + `host-llm-up`) |
| Verify conductor↔GPU | `make wire` |
| Dry-run (no publish) | `make dry-run` |
| Real batch | `make trigger` |
| Approve held videos | `make review` |
| Weekly audit / floor | `make audit` / `make calibrate` |
| List all targets | `make help` |
