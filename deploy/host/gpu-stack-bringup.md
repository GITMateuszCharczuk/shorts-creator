# GPU-stack bring-up — Windows RTX 5070 Ti + WSL2

> Reproducible install + verification of the in-process GPU stack the conductor's stages import
> (torch/CLIP/WhisperX/Kokoro), validated on-box **2026-06-15** on the RTX 5070 Ti (Blackwell,
> sm_120). Pairs with [local-bringup-report.md](local-bringup-report.md). The conductor runs in the
> **WSL2 Linux runtime** (ADR 0015) — these libs install into a WSL2 venv, NOT the Windows `.venv`.
>
> **Scope:** this covers the libs that stages import *in-process* (lazy imports per CLAUDE.md). The
> two GPU *services* reached over HTTP — **Ollama** (LLM/VLM, already up) and **ComfyUI** (image/video,
> §4 below, not yet installed) — and the **Remotion/Node** render layer (§5) are tracked separately.

## 0. Why a separate venv
`uv run` re-syncs the project env to `uv.lock`, which **deliberately excludes** torch/clip/whisperx/
kokoro (GPU-free CI never installs them — CLAUDE.md). So the GPU libs live in a **dedicated venv** and
you invoke its Python **directly** — never via `uv run` (which would uninstall them):

```
GPU venv:        /root/.venv-sc-linux      # torch + clip + whisperx + kokoro + dev/test deps
GPU-free venv:   /root/.venv-sc-cifree     # `uv sync` only — the CI-parity fast suite
```

## 1. Prerequisites (verified present)
- **WSL2 Ubuntu** sees the GPU: `nvidia-smi -L` → `NVIDIA GeForce RTX 5070 Ti`. (No `nvcc`/CUDA
  toolkit needed — the torch wheels bundle their own CUDA 12.8 runtime.)
- **ffmpeg 8.0.1** in WSL2 (`ffmpeg -version`) — used by `shared/safety/probe.py` + the frame seams.
- **uv 0.11.21** at `/root/.local/bin/uv`; WSL2 ext4 disk had ~954 GB free.

## 2. Install (the exact commands that worked)
```bash
UV=/root/.local/bin/uv
PY=/root/.venv-sc-linux/bin/python

# 2a. torch + torchvision for Blackwell (sm_120) — the cu128 wheel index is the one that works.
$UV pip install --python $PY torch torchvision --index-url https://download.pytorch.org/whl/cu128

# 2b. the in-process stage libs (open-clip ranks visuals, whisperx aligns captions, kokoro is TTS).
#     NB: whisperx/kokoro pin torch down to 2.8.0+cu128 — still CUDA-True + Blackwell-capable.
$UV pip install --python $PY open-clip-torch whisperx kokoro soundfile

# 2c. Kokoro's G2P (misaki) needs a spaCy English model; without it, misaki shells out to download
#     one through the WRONG interpreter (the Windows .venv) and the live TTS test SystemExit(2)s.
#     Install the model wheel directly (the uv-made venv has no pip for `spacy download`):
$UV pip install --python $PY \
  https://github.com/explosion/spacy-models/releases/download/en_core_web_sm-3.8.0/en_core_web_sm-3.8.0-py3-none-any.whl
```

### Verified versions (2026-06-15)
| Package | Version | Note |
|---|---|---|
| torch | **2.8.0+cu128** | `torch.cuda.is_available()` True; `get_device_capability` `(12, 0)` = sm_120 |
| torchvision | (cu128 match) | for open-clip image preprocessing |
| open-clip-torch | 3.3.0 | `shared/visual/clip.py::ClipRanker` |
| whisperx | 3.8.6 | `stages/s03_subs` forced alignment (see §3) |
| kokoro | 0.9.4 | `shared/adapters/real.py::KokoroBackend` (Kokoro-82M) |
| soundfile | 0.14.0 | WAV IO |
| en_core_web_sm | 3.8.0 | spaCy model for misaki G2P |

## 3. Verify (live integration tests — all green on-box)
Run with the **GPU venv Python directly** (never `uv run`):
```bash
cd /mnt/c/Users/mateusz/Documents/GitHub/shorts-creator
PY=/root/.venv-sc-linux/bin/python
$PY -m pytest -m integration tests/test_clip.py tests/test_s02_voice.py tests/test_s03_subs.py \
   tests/test_safety_probe.py
```
First runs **download model weights** (CLIP laion2b ~600 MB, wav2vec2 align ~360 MB, Kokoro-82M,
HF-cached afterwards). Confirmed PASS: `test_clip_ranker_scores_real_image`, `test_kokoro_tts_live`,
`test_whisperx_align_live`, `test_probe_against_real_ffmpeg`.

Full on-box drift-catcher (`$PY -m pytest -m integration`): **10 passed, 1 skipped, 7 env-gated
failures** — the 7 are all infra, not code: ComfyUI (§4) not installed; Ollama/QwenVL `ConnectError`
(WSL2→Windows-Ollama NAT, §6 — both pass Windows-native); 2× k8s smoke (no kind cluster); Remotion
compositor + throughput_gate (§5, no Node layer / no prior `timing.jsonl`).

> The GPU venv has torch/clip/kokoro installed, so two **GPU-free invariant** tests
> (`test_clip_module_imports_without_torch`, `test_real_module_imports_without_host_only_deps`)
> fail *there* by design — they assert the host-only deps are ABSENT. Validate the fast suite in the
> **`/root/.venv-sc-cifree`** venv (or trust CI), never in the GPU venv.

## 4. ComfyUI (image/video gen) — NOT yet installed; do NOT invent the graph
`shared/adapters/real.py::ComfyUIBackend._build_graph()` / `._await_output()` are still
`NotImplementedError`. These were **deliberately left unwired**: the ComfyUI workflow JSON (Flux for
`generate_image`, LTX for `img2vid`, the restore graph) is instance-specific and MUST be authored
against a **running ComfyUI** and verified node-by-node — never hand-fabricated (CLAUDE.md "never
invent API fields"). Bring-up steps when ready:
1. Install ComfyUI on the host (it runs as an HTTP service, like Ollama); pull the Flux + LTX models
   (large — Flux is ~24 GB). Point `cfg.hosts.comfy_url` at it.
2. In the ComfyUI UI, build the flux / ltx / restore graphs; export each via **"Save (API Format)"**
   to get the exact `/prompt` JSON. Store them as the graph templates keyed by `graph_version`.
3. Implement `_build_graph` (fill prompt/image/seed into the exported template) and `_await_output`
   (poll `/history/{prompt_id}` until done, return the output file path) against the REAL responses.
4. `test_adapters_comfy.py::test_generate_image_live` is the drift-catcher — make it green live.

## 5. Remotion/Node render layer — NOT in WSL2 yet
`test_throughput.py::test_compositor_within_budget` shells out to `npx remotion render` and fails
(exit 1) because the Node/Remotion deps aren't installed in the WSL2 runtime. (Node + `npm ci` were
done on the **Windows** side per the first bring-up report, but the conductor renders from WSL2.)
Install Node in WSL2 and `npm ci` in the Remotion project dir before a real render stage runs there.

## 6. Ollama reachability from WSL2 (known NAT gap)
Ollama binds Windows `127.0.0.1:11434`; WSL2 is in **NAT mode**, so `OllamaBackend`/`QwenVLBackend`
live tests `ConnectError` from inside WSL2 (they pass **Windows-native**, where 127.0.0.1 resolves).
Options before a real nightly run (pick one): bind Ollama to `0.0.0.0` (`OLLAMA_HOST=0.0.0.0`) and
point `cfg.hosts.ollama_url` at the WSL2 host gateway; switch WSL2 to **mirrored** networking
(`.wslconfig` `networkingMode=mirrored`); or run Ollama inside WSL2. The conductor must run where it
can reach Ollama — keep `host_health_gate` (preflight) pointing at the reachable URL.

## 7. Teardown / reclaim
The GPU venvs are disposable: `rm -rf /root/.venv-sc-linux /root/.venv-sc-cifree`. HF model caches
live under `~/.cache/huggingface` (delete to reclaim the multi-GB weights).
