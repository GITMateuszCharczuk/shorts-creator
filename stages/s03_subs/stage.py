import json

from shared.captions.ass import build_ass
from shared.ctx import StageContext, StageResult
from shared.stage import StageManifest, stage


def tag_emphasis(aligned: list[dict], emphasis_words: set[str]) -> list[dict]:
    ew = {w.lower() for w in emphasis_words}

    def hit(word: str) -> bool:
        w = word.lower()
        # match the raw token first (so "3.2%" / "$1.5m" punch words match), then a
        # sentence-punctuation-stripped form — but never strip % or $ (they carry meaning).
        return w in ew or w.strip(".,!?") in ew

    # .get: WhisperX can emit silence segments without a "word" key
    return [{**w, "emphasis": hit(w.get("word", ""))} for w in aligned]


@stage(StageManifest(
    id="03",
    inputs=["script", "narration"],
    outputs=["captions", "word_timings"],
    compute="cpu",
))
def run(ctx: StageContext) -> StageResult:
    script = json.loads(ctx.read_input("script").read_text())
    script_text = " ".join(b.get("text", "") for b in script.get("narration_beats", []))
    aligned = _align_to_script(ctx.read_input("narration"), script_text)  # WhisperX, integration
    emphasis = {w for c in script.get("captions", []) for w in c.get("emphasis", [])}
    words = tag_emphasis(aligned, emphasis)
    ass = build_ass(
        words,
        max_words=int(ctx.config.get("caption_max_words", 4)),
        font=ctx.config.get("brand_font", "Inter"),
        emphasis_hex=ctx.config.get("emphasis_hex", "00E5FF"),
        safe_bottom_pct=int(ctx.config.get("safe_bottom_pct", 18)),
    )
    out = ctx.write_output("captions")
    out.write_text(ass)
    wt = ctx.write_output("word_timings")  # word-level timings consumed by Stage 05 (M2 compositor)
    wt.write_text(json.dumps(words))
    ctx.log.info("captions built", lines=ass.count("Dialogue:"))
    return StageResult(outputs={"captions": out, "word_timings": wt})


def _align_to_script(narration_wav, script_text: str) -> list[dict]:
    import whisperx  # host-only (lazy import; GPU-free CI never installs it)

    device = "cpu"
    sr = 16000  # whisperx.audio.SAMPLE_RATE
    audio = whisperx.load_audio(str(narration_wav), sr)
    duration = float(len(audio)) / sr

    # Forced alignment of the KNOWN script text to the audio (not transcription):
    # whisperx.align takes a transcript (list of SingleSegment) + the audio, and
    # places each word in time. One segment spanning the whole clip carries the text.
    transcript = [{"start": 0.0, "end": duration, "text": script_text.strip()}]
    model, metadata = whisperx.load_align_model(language_code="en", device=device)
    result = whisperx.align(
        transcript,
        model,
        metadata,
        audio,
        device,
        return_char_alignments=False,
    )

    # AlignedTranscriptionResult -> {"segments": [...], "word_segments": [{word,start,end,score}]}.
    # Be defensive: WhisperX can emit a word entry missing "start"/"end" when it cannot
    # confidently place it; back-fill from the previous word's end so downstream
    # (build_ass / Stage 05) never KeyErrors and timings stay monotonic.
    words: list[dict] = []
    prev_end = 0.0
    for w in result.get("word_segments", []):
        text = w.get("word", "")
        if not text:
            continue
        start = w.get("start")
        end = w.get("end")
        # clamp to prev_end so timings are monotonic even if WhisperX returns an
        # overlapping/missing start (captions must never run backwards).
        start = prev_end if start is None else max(prev_end, float(start))
        end = start if end is None else max(start, float(end))
        words.append({"word": text, "start": start, "end": end})
        prev_end = end
    return words
