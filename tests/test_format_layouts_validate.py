import json
from pathlib import Path

import pytest

from shared.schema import SchemaError, SchemaRegistry

REG = SchemaRegistry()

ROOT = Path(__file__).resolve().parents[1]
ALL_FORMATS = [
    "ranked_list",
    "head_to_head",
    "myth_buster",
    "explainer",
    "news_reaction",
    "cautionary_tale",
    "surprising_stat",
    "how_to_steps",
]


@pytest.mark.parametrize("fmt", ALL_FORMATS)
def test_layout_validates(fmt):
    REG.validate("layout", json.loads((ROOT / f"formats/{fmt}/layout.json").read_text()))


def _script(layout_data: dict) -> dict:
    return {
        "schema_version": "1.0.0",
        "format": layout_data["kind"],
        "treatment": {
            "thesis": "t",
            "angle": "a",
            "tone": "x",
            "visual_motif": ["m"],
            "energy_curve": [0.3, 1.0],
        },
        "hook": {
            "spoken": "h",
            "on_screen_text": "h",
            "first_frame_visual": "card",
            "duration": 1.8,
        },
        "narration_beats": [{"text": "n"}],
        "captions": [{"text": "c"}],
        "music": {"mood": "confident", "energy": "mid"},
        "platform_meta": {
            "youtube": {
                "title": "t",
                "description": "Not advice.",
                "hashtags": ["x"],
            }
        },
        "claims": [],
        "disclaimer": "Not financial advice.",
        "layout_data": layout_data,
    }


_VALID_INSTANCES = [
    pytest.param(
        {
            "kind": "myth_buster",
            "claim": {"text": "You need 10k to start investing"},
            "why_wrong": {"text": "Fractional shares exist"},
            "truth": {"text": "You can start with $1"},
        },
        id="myth_buster",
    ),
    pytest.param(
        {
            "kind": "explainer",
            "concept": {"title": "Compound interest"},
            "steps": [{"label": "Year 1", "value": "$100"}],
            "takeaway": {"text": "Start early"},
        },
        id="explainer",
    ),
    pytest.param(
        {
            "kind": "news_reaction",
            "event": {"headline": "Fed raises rates", "source_ref": "reuters.fed_2024"},
            "implications": [{"text": "Mortgage costs rise"}],
            "takeaway": {"text": "Lock in rates now"},
        },
        id="news_reaction",
    ),
    pytest.param(
        {
            "kind": "cautionary_tale",
            "setup": {"text": "Bought at the top"},
            "mistake": {"text": "No stop-loss"},
            "cost": {"stat": "-40%"},
            "lesson": {"text": "Always set a stop-loss"},
        },
        id="cautionary_tale",
    ),
    pytest.param(
        {
            "kind": "surprising_stat",
            "stat": {"value": "90%", "source_ref": "market.day_traders"},
            "unpack": {"text": "u"},
            "so_what": {"text": "s"},
        },
        id="surprising_stat",
    ),
    pytest.param(
        {
            "kind": "how_to_steps",
            "steps": [{"n": 1, "title": "Open account", "body": "Go to broker site"}],
        },
        id="how_to_steps",
    ),
]


@pytest.mark.parametrize("layout_data", _VALID_INSTANCES)
def test_new_layout_kinds_validate(layout_data: dict) -> None:
    REG.validate("script", _script(layout_data))


def test_surprising_stat_layout_data_validates() -> None:
    REG.validate(
        "script",
        _script(
            {
                "kind": "surprising_stat",
                "stat": {"value": "90%", "source_ref": "market.day_traders"},
                "unpack": {"text": "u"},
                "so_what": {"text": "s"},
            }
        ),
    )


def test_malformed_layout_data_rejected() -> None:
    with pytest.raises(SchemaError):
        REG.validate(
            "script",
            _script(
                {
                    "kind": "surprising_stat",
                    "stat": {"value": "90%"},  # missing source_ref
                }
            ),
        )


def test_zero_step_formats_rejected():
    # a steps/implications array with 0 entries would produce 0 render beats — fail at the gate
    with pytest.raises(SchemaError):
        REG.validate("script", _script({"kind": "how_to_steps", "steps": []}))
    with pytest.raises(SchemaError):
        REG.validate("script", _script({"kind": "explainer", "concept": {"title": "t"},
                                        "steps": [], "takeaway": {"text": "t"}}))


def test_indexed_bind_resolves_and_missing_raises():
    import pytest as _pt

    from shared.layout.bind import BindError, _exists
    from shared.layout.resolve import _resolve_bind
    beat = {"kind": "implication", "implications": [{"text": "first"}]}
    assert _exists("implications.0.text", beat) is True
    assert _resolve_bind("implications.0.text", beat, {"params": {}}) == "first"
    with _pt.raises(BindError):
        _resolve_bind("implications.5.text", beat, {"params": {}})


# ---------------------------------------------------------------------------
# Beat building -> resolve(): every format must render its OWN layout with no
# missing binds. Multi-item lists exercise the per-item beat count.
# ---------------------------------------------------------------------------

_RENDERABLE: dict[str, dict] = {
    "ranked_list": {"kind": "ranked_list", "items": [
        {"rank": 1, "title": "Alpha", "body": "b1", "media_query": "q1", "stat": "9.1%"},
        {"rank": 2, "title": "Beta", "body": "b2", "media_query": "q2", "stat": "7.4%"},
        {"rank": 3, "title": "Gamma", "body": "b3", "media_query": "q3", "stat": "5.0%"},
    ]},
    "head_to_head": {"kind": "head_to_head",
                     "side_a": {"media_query": "qa", "label": "A"},
                     "side_b": {"media_query": "qb", "label": "B"},
                     "verdict": {"text": "A wins"},
                     "round": [{"metrics": {"speed": "fast"}}, {"metrics": {"cost": "low"}}]},
    "explainer": {"kind": "explainer", "concept": {"title": "Compound interest"},
                  "steps": [{"label": "Year 1", "value": "$100"},
                            {"label": "Year 2", "value": "$110"}],
                  "takeaway": {"text": "Start early"}},
    "myth_buster": {"kind": "myth_buster", "claim": {"text": "You need 10k to start"},
                    "why_wrong": {"text": "Fractional shares exist"},
                    "truth": {"text": "You can start with $1"}},
    "news_reaction": {"kind": "news_reaction",
                      "event": {"headline": "Fed raises rates", "source_ref": "reuters.fed"},
                      "implications": [{"text": "Mortgages rise"}, {"text": "Savings yield up"}],
                      "takeaway": {"text": "Lock in rates"}},
    "cautionary_tale": {"kind": "cautionary_tale", "setup": {"text": "Bought the top"},
                        "mistake": {"text": "No stop-loss"}, "cost": {"stat": "-40%"},
                        "lesson": {"text": "Always set a stop-loss"}},
    "surprising_stat": {"kind": "surprising_stat",
                        "stat": {"value": "90%", "source_ref": "market.day_traders"},
                        "unpack": {"text": "u"}, "so_what": {"text": "s"}},
    "how_to_steps": {"kind": "how_to_steps", "steps": [
        {"n": 1, "title": "Open account", "body": "go to broker"},
        {"n": 2, "title": "Fund it", "body": "transfer cash"},
        {"n": 3, "title": "Buy index", "body": "pick a broad ETF"}]},
}


def _expected_beat_count(ld: dict) -> int:
    return {
        "ranked_list": lambda d: len(d["items"]),
        "head_to_head": lambda d: len(d["round"]) + 1,
        "explainer": lambda d: 1 + len(d["steps"]) + 1,
        "myth_buster": lambda d: 2,
        "news_reaction": lambda d: 1 + len(d["implications"]) + 1,
        "cautionary_tale": lambda d: 4,
        "surprising_stat": lambda d: 3,
        "how_to_steps": lambda d: len(d["steps"]),
    }[ld["kind"]](ld)


@pytest.mark.parametrize("fmt", ALL_FORMATS)
def test_every_format_resolves_with_no_missing_binds(fmt):
    # the real wiring test: build beats, then resolve the format's OWN layout against them.
    # resolve() runs _resolve_bind for every APPLICABLE region, so a beat missing any bound
    # root (e.g. the bg_media query) raises BindError here.
    from shared.layout.resolve import resolve
    from stages.s05_render.stage import _beats_from_script

    layout = json.loads((ROOT / f"formats/{fmt}/layout.json").read_text())
    ld = _RENDERABLE[fmt]
    beats = _beats_from_script({"layout_data": ld})
    assert len(beats) == _expected_beat_count(ld) >= 1

    timings = [{"start": float(i), "end": float(i) + 1.0} for i in range(len(beats))]
    manifest = resolve(
        layout=layout, beat_data={"beats": beats}, brand_kit={}, timings=timings, seed=7,
        media={i: f"clip{i}.mp4" for i in range(len(beats))},
    )
    assert len(manifest["scenes"]) == len(beats)
    # each scene must carry at least one LAYOUT-SPECIFIC region — not just the §6 caption/brand
    # bug that resolve() injects on every scene. Otherwise a builder emitting a wrong beat["kind"]
    # (all on:-gated content regions skipped) would still pass.
    assert all(
        any(r["name"] not in {"caption", "brand_overlay"} for r in s["regions"])
        for s in manifest["scenes"]
    )
    # scene kinds are exactly the beat kinds, in order
    assert [s["kind"] for s in manifest["scenes"]] == [b["kind"] for b in beats]


def test_unknown_layout_kind_has_no_builder():
    with pytest.raises(ValueError, match="no beat builder"):
        from stages.s05_render.stage import _beats_from_script
        _beats_from_script({"layout_data": {"kind": "not_a_real_format"}})
